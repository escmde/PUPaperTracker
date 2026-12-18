using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PUPaperTracker.Data;
using PUPaperTracker.Helpers;
using PUPaperTracker.Models;
using PUPaperTracker.Services;

namespace PUPaperTracker.Controllers;

[Authorize(Roles = "Faculty")]
public class FacultyController : Controller
{
    // One approval at a time: prevents two concurrent approvals for the same course code.
    private static readonly SemaphoreSlim ApprovalGate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly RepositoryService _repo;
    private readonly SimilarityService _sim;
    private readonly ArchiveCache _cache;
    private readonly ArchiveService _archive;

    public FacultyController(AppDbContext db, RepositoryService repo, SimilarityService sim, ArchiveCache cache,
        ArchiveService archive)
    {
        _db = db;
        _repo = repo;
        _sim = sim;
        _cache = cache;
        _archive = archive;
    }

    // Faculty dashboard: proposals assigned to ME (the adviser of the course), separated by course code.
    // Inside each course code are separate cards for each group / individual. Rejected history is removed:
    // once faculty approves one proposal or selects one for revision, the alternatives of that group for
    // that course code are discarded (see ProposalGrouping.IsDiscarded).
    public async Task<IActionResult> Index()
    {
        var me = User.GetUserId();
        var all = await _db.Proposals.Include(p => p.Student).Include(p => p.CoAuthors)
            .Where(p => !p.IsDeleted)
            .OrderByDescending(p => p.SubmittedAt).ToListAsync();
        var discardedIds = all.Where(p => ProposalGrouping.IsDiscarded(p, all)).Select(p => p.Id).ToHashSet();
        var mine = all.Where(p => p.FacultyId == me).OrderByDescending(p => p.SubmittedAt).ToList();
        var courseTitles = await _db.Courses.AsNoTracking()
            .ToDictionaryAsync(c => c.Code.ToUpperInvariant(), c => c.Title);

        var dashboard = new FacultyDashboardViewModel();

        foreach (var group in ProposalGrouping.BuildGroups(mine))
        {
            var active = group.Where(p => !discardedIds.Contains(p.Id)).ToList();
            if (active.Count == 0) continue;

            var members = active.SelectMany(p => p.GetAuthors())
                .GroupBy(a => a.Id).Select(g => g.First())
                .OrderBy(a => a.FullName).ToList();

            foreach (var courseGroup in active.GroupBy(p => (p.CourseCode ?? "").ToUpperInvariant()))
            {
                var list = courseGroup.OrderByDescending(p => p.SubmittedAt).ToList();
                var code = list[0].CourseCode ?? "";
                var capacity = ProposalGrouping.CapacityFor(group, code);
                var section = dashboard.Courses.FirstOrDefault(c =>
                    string.Equals(c.CourseCode, code, StringComparison.OrdinalIgnoreCase));
                if (section == null)
                {
                    section = new FacultyCourseSectionViewModel
                    {
                        CourseCode = string.IsNullOrWhiteSpace(code) ? "No course" : code,
                        CourseTitle = !string.IsNullOrWhiteSpace(code) && courseTitles.TryGetValue(code.ToUpperInvariant(), out var title)
                            ? title : ""
                    };
                    dashboard.Courses.Add(section);
                }
                section.Groups.Add(new FacultyProposalGroupViewModel
                {
                    Members = members,
                    Proposals = list,
                    RejectionCount = capacity.RejectionCount,
                    HasApproved = capacity.HasApproved,
                    AllRejected = capacity.AllRejected
                });
            }
        }

        dashboard.Courses = dashboard.Courses.OrderBy(c => c.CourseCode == "No course")
            .ThenBy(c => c.CourseCode).ToList();
        foreach (var section in dashboard.Courses)
            section.Groups = section.Groups.OrderBy(g => g.Members.FirstOrDefault()?.FullName).ToList();

        // Summary counts for the header stat cards
        var shown = mine.Where(p => !discardedIds.Contains(p.Id)).ToList();
        ViewBag.PendingCount = shown.Count(p => p.Status is ProposalStatus.Passed or ProposalStatus.Flagged);
        ViewBag.ApprovedCount = shown.Count(p => p.Status == ProposalStatus.Approved && !p.HasUnresolvedComments);
        ViewBag.ReevaluateCount = shown.Count(p => p.Status == ProposalStatus.Resubmitted
            || (p.Status == ProposalStatus.Approved && p.HasUnresolvedComments));

        return View(dashboard);
    }

    // Open one proposal assigned to me. The reviewer is the faculty assigned to the proposal's course.
    [HttpGet]
    public async Task<IActionResult> Review(int id)
    {
        var proposal = await FindAssignedProposalAsync(id);
        if (proposal == null) return NotFound();

        var all = await _db.Proposals.Include(p => p.Student).Include(p => p.CoAuthors)
            .Where(p => !p.IsDeleted).ToListAsync();
        // A discarded alternative is no longer part of the active workflow.
        if (ProposalGrouping.IsDiscarded(proposal, all)) return NotFound();

        var group = ProposalGrouping.GroupForProposal(all, proposal);
        var discardedIds = all.Where(p => ProposalGrouping.IsDiscarded(p, all)).Select(p => p.Id).ToHashSet();
        ViewBag.GroupProposals = group.Where(p => !discardedIds.Contains(p.Id)
            && ProposalGrouping.SameCourse(p, proposal.CourseCode)).ToList();
        ViewBag.GroupCapacity = ProposalGrouping.CapacityFor(group, proposal.CourseCode);
        ViewBag.GroupHasApproved = ProposalGrouping.GroupHasApproved(group);
        ViewBag.Limits = SimilarityLimits.CreateSettings();
        ViewBag.Reviews = await _db.ProposalReviews.AsNoTracking()
            .Include(r => r.Adviser)
            .Where(r => r.ProposalId == proposal.Id)
            .OrderByDescending(r => r.CreatedAt).ToListAsync();
        ViewBag.Versions = await _db.ProposalVersions.AsNoTracking()
            .Where(v => v.ProposalId == proposal.Id)
            .OrderByDescending(v => v.VersionNumber).ToListAsync();
        ViewBag.Course = await _db.Courses.AsNoTracking().Include(c => c.Faculty)
            .FirstOrDefaultAsync(c => c.Code == proposal.CourseCode);
        return View(proposal);
    }

    // Approve or request a revision. No accept/decline step: the course adviser reviews directly.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(int id, string decision, string? comment, string? finding)
    {
        if (decision is not ("approve" or "revise")) return BadRequest();

        await ApprovalGate.WaitAsync();
        try
        {
            var proposal = await FindAssignedProposalAsync(id);
            if (proposal == null) return NotFound();

            // A discarded alternative cannot be reviewed or acted on.
            var allNow = await _db.Proposals.Include(p => p.Student).Include(p => p.CoAuthors)
                .Where(p => !p.IsDeleted).ToListAsync();
            if (ProposalGrouping.IsDiscarded(proposal, allNow)) return NotFound();

            // Final approval with no open comment is complete and cannot be decided again
            if (proposal.Status == ProposalStatus.Approved && !proposal.HasUnresolvedComments)
                return BadRequest();

            var previousStatus = proposal.Status;
            var previousComment = proposal.FacultyComment;
            var previousFinding = proposal.ExaminationFinding;

            // A flagged proposal must be examined manually first: the adviser records what the similarities are
            if (proposal.IsFlagged)
            {
                if (finding == null || !ExaminationFindings.All.Contains(finding))
                {
                    TempData["Error"] = "Choose the finding of your manual examination first.";
                    return RedirectToAction(nameof(Review), new { id });
                }
                if (decision == "approve" && finding == ExaminationFindings.Copied)
                {
                    TempData["Error"] = "A proposal with substantial copied content cannot be approved. Request a revision instead.";
                    return RedirectToAction(nameof(Review), new { id });
                }
                proposal.ExaminationFinding = finding;
            }
            else
            {
                proposal.ExaminationFinding = null;
            }

            var trimmedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

            if (decision == "approve")
            {
                // One approved proposal per course code. Another approved proposal for the same course blocks this one.
                var all = await _db.Proposals.Include(p => p.Student).Include(p => p.CoAuthors)
                    .Where(p => !p.IsDeleted).ToListAsync();
                if (ProposalGrouping.OtherApprovedInCourse(all, proposal.Id, proposal.CourseCode))
                {
                    TempData["Error"] = $"Another proposal for {proposal.CourseCode} is already approved. Only one proposal can be approved per course code.";
                    return RedirectToAction(nameof(Review), new { id });
                }

                proposal.Status = ProposalStatus.Approved;
                proposal.FacultyComment = trimmedComment;
                proposal.CommentsResolved = trimmedComment == null;
                proposal.ArchivedAt ??= DateTime.Now;

                // An approved title is recorded in the similarity archive so future checks compare against it.
                if (!await _db.ArchivePapers.AnyAsync(a => a.ProposalId == proposal.Id))
                {
                    _db.ArchivePapers.Add(new ArchivePaper
                    {
                        Title = proposal.Title,
                        Authors = string.Join(", ", proposal.GetAuthors().Select(a => a.FullName)),
                        Year = DateTime.Now.Year,
                        Abstract = proposal.Abstract,
                        FileName = proposal.FileName,
                        ExtractedText = proposal.ExtractedText,
                        ProposalId = proposal.Id,
                        CourseCode = proposal.CourseCode
                    });
                }
            }
            else
            {
                proposal.Status = ProposalStatus.RevisionRequested;
                proposal.FacultyComment = trimmedComment;
                proposal.CommentsResolved = false;
            }

            // Permanent adviser review history
            _db.ProposalReviews.Add(new ProposalReview
            {
                ProposalId = proposal.Id,
                AdviserId = User.GetUserId(),
                Decision = decision == "approve" ? "Approved" : "Revision requested",
                Comment = trimmedComment,
                Finding = proposal.ExaminationFinding,
                VersionNumber = proposal.Version,
                CreatedAt = DateTime.Now
            });

            if (proposal.Status != previousStatus
                || !string.Equals(proposal.FacultyComment, previousComment, StringComparison.Ordinal)
                || !string.Equals(proposal.ExaminationFinding, previousFinding, StringComparison.Ordinal))
            {
                var update = decision == "approve"
                    ? (trimmedComment == null
                        ? "Your adviser approved the proposal. No further corrections are needed."
                        : "Your adviser approved the proposal and left a comment. You can resubmit it for re-evaluation.")
                    : "Your adviser requested a revision.";
                await AddProposalNotificationsAsync(proposal, update, proposal.FacultyComment);
            }

            await _db.SaveChangesAsync();

            // Counter reset: when the proposal is approved with no remaining comments and no other
            // proposal of the same group and course code has open comments, reset the counter to 0/3.
            if (decision == "approve" && proposal.CommentsResolved)
                await ResetCounterIfResolvedAsync(proposal);

            if (decision == "approve") _cache.Invalidate();   // the similarity archive has a new title

            TempData["Success"] = decision == "approve"
                ? (trimmedComment == null
                    ? $"\"{proposal.Title}\" was approved. It is now in Approved Groups and in the student's Archived Proposals."
                    : $"\"{proposal.Title}\" was approved with a comment. It is in Resubmit / Re-evaluate until the corrections are confirmed.")
                : $"A revision was requested for \"{proposal.Title}\".";
            return RedirectToAction(nameof(Index));
        }
        finally
        {
            ApprovalGate.Release();
        }
    }

    // Resets the submission counter for the proposal's group and course code when every comment is resolved.
    private async Task ResetCounterIfResolvedAsync(Proposal proposal)
    {
        var all = await _db.Proposals.Include(p => p.Student).Include(p => p.CoAuthors)
            .Where(p => !p.IsDeleted).ToListAsync();
        var group = ProposalGrouping.GroupForProposal(all, proposal);

        // Only reset when no proposal of this group and course code still has an open comment or an
        // unfinished re-evaluation. Other proposals with no comments do not block the reset.
        var courseProposals = group.Where(p => ProposalGrouping.SameCourse(p, proposal.CourseCode)).ToList();
        var stillOpen = courseProposals.Any(p => !p.CommentsResolved);
        if (stillOpen) return;

        foreach (var p in courseProposals) p.CountsTowardLimit = false;
        await _db.SaveChangesAsync();
    }

    // Capstone repository (same V2 repository screen, with faculty-scoped links)
    public async Task<IActionResult> Repository(string? q, string? source, int? yearFrom, int? yearTo)
    {
        var page = new RepositoryPageViewModel
        {
            Query = q,
            Source = NormalizeSource(source),
            YearFrom = NormalizeYear(yearFrom),
            YearTo = NormalizeYear(yearTo),
            DetailsController = nameof(FacultyController).Replace("Controller", ""),
            ViewPdfAction = nameof(DocumentController.ViewRepository),
            DownloadPdfAction = nameof(DocumentController.DownloadRepository)
        };
        return View(await _repo.SearchPageAsync(page));
    }

    // Faculty paper details (same shared layout as the student / guest repository)
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var paper = await _repo.FindRepositoryPaperAsync(id);
        if (paper == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("PaperUnavailable", "This paper is not available in the repository.");
        }

        return View(new PaperDetailsViewModel
        {
            Paper = paper,
            HasStoredFile = !string.IsNullOrWhiteSpace(paper.FileName),
            CanOpenPdf = _archive.ResolvePublicPdfPath(paper) != null,
            BackController = "Faculty",
            BackAction = nameof(Repository),
            ViewPdfAction = nameof(DocumentController.ViewRepository),
            DownloadPdfAction = nameof(DocumentController.DownloadRepository)
        });
    }

    // Title uniqueness check, same as the student side
    [HttpGet]
    public IActionResult TitleCheck() => View(new TitleCheckViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TitleCheck(TitleCheckViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        model.Matches = await _sim.CheckTitleAsync(model.Title);
        model.Threshold = SimilarityLimits.TitleThreshold;
        return View(model);
    }

    // A faculty member can only open proposals assigned to them for the course they handle.
    private async Task<Proposal?> FindAssignedProposalAsync(int proposalId)
    {
        var me = User.GetUserId();
        var proposal = await _db.Proposals.Include(p => p.Student).Include(p => p.CoAuthors).Include(p => p.Matches)
            .FirstOrDefaultAsync(p => p.Id == proposalId && p.FacultyId == me && !p.IsDeleted);
        if (proposal == null) return null;

        // When the course exists, the reviewer must be the faculty assigned to that course
        var course = await _db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Code == proposal.CourseCode);
        if (course != null && course.FacultyId != me) return null;
        return proposal;
    }

    private static string NormalizeSource(string? source) => source?.ToLowerInvariant() switch
    {
        "archive" => "archive",
        _ => "all"
    };

    private static int? NormalizeYear(int? year) =>
        year.HasValue && year.Value >= 1900 && year.Value <= 2100 ? year.Value : null;

    private async Task AddProposalNotificationsAsync(Proposal proposal, string update, string? remarks)
    {
        var recipientIds = proposal.CoAuthors.Select(author => author.Id)
            .Append(proposal.StudentId)
            .Distinct()
            .ToList();

        var adviserName = User.Identity?.Name ?? "Your adviser";
        var now = DateTime.Now;
        _db.ProposalNotifications.AddRange(recipientIds.Select(recipientId => new ProposalNotification
        {
            RecipientUserId = recipientId,
            ProposalId = proposal.Id,
            ProposalTitle = proposal.Title,
            AdviserName = adviserName,
            UpdateText = update,
            Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(),
            CreatedAt = now,
            IsRead = false
        }));
        await Task.CompletedTask;
    }
}
