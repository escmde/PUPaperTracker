using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PUPaperTracker.Data;
using PUPaperTracker.Helpers;
using PUPaperTracker.Models;
using PUPaperTracker.Services;

namespace PUPaperTracker.Controllers;

[Authorize(Roles = "Student")]
public class StudentController : Controller
{
    private const long MaxFileSize = 20 * 1024 * 1024; // 20 MB
    private const int MaxCoAuthors = 4;
    private const int MaxGroupProposals = 3;

    private readonly AppDbContext _db;
    private readonly PdfTextService _pdf;
    private readonly SimilarityService _sim;
    private readonly RepositoryService _repo;
    private readonly ArchiveCache _cache;
    private readonly ArchiveService _archive;
    private readonly ILogger<StudentController> _logger;

    public StudentController(AppDbContext db, PdfTextService pdf, SimilarityService sim, RepositoryService repo,
        ArchiveCache cache, ArchiveService archive, ILogger<StudentController> logger)
    {
        _db = db;
        _pdf = pdf;
        _sim = sim;
        _repo = repo;
        _cache = cache;
        _archive = archive;
        _logger = logger;
    }

    // Student portal home: Active Proposals, Resubmit / For Revision and Archived Proposals.
    public async Task<IActionResult> Index()
    {
        var id = User.GetUserId();
        var all = await _db.Proposals
            .Include(p => p.Faculty).Include(p => p.Student).Include(p => p.CoAuthors)
            .Include(p => p.Matches)
            .Where(p => !p.IsDeleted).OrderByDescending(p => p.SubmittedAt).ToListAsync();

        var visible = all.Where(p => p.StudentId == id || p.CoAuthors.Any(c => c.Id == id)).ToList();
        var discardedIds = all.Where(p => ProposalGrouping.IsDiscarded(p, all)).Select(p => p.Id).ToHashSet();
        var editableIds = new HashSet<int>();
        var courseCards = new List<StudentCourseCardViewModel>();

        foreach (var groupProposals in ProposalGrouping.BuildGroups(all))
        {
            var groupVisible = groupProposals
                .Where(p => p.StudentId == id || p.CoAuthors.Any(c => c.Id == id))
                .ToList();
            if (groupVisible.Count == 0) continue;

            var members = groupVisible.SelectMany(p => p.GetAuthors())
                .GroupBy(a => a.Id).Select(g => g.First())
                .OrderBy(a => a.FullName).ToList();
            foreach (var proposal in groupVisible.Where(p => p.StudentId == id && !discardedIds.Contains(p.Id)))
            {
                if (proposal.Status == ProposalStatus.Approved && proposal.HasUnresolvedComments)
                    editableIds.Add(proposal.Id);
                else if (proposal.Status == ProposalStatus.RevisionRequested)
                    editableIds.Add(proposal.Id);
            }

            // One separate card per course code. The counter and the proposals of one course code
            // never share a card with another course code.
            var courseCodes = groupVisible.Select(p => p.CourseCode)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (courseCodes.Count == 0) courseCodes.Add("");
            foreach (var code in courseCodes)
            {
                var cap = ProposalGrouping.CapacityFor(groupProposals, code);
                // An approved course code no longer shows an active counter card: the approved
                // proposal lives in Archived Proposals and its alternatives are discarded.
                if (cap.HasApproved) continue;

                var courseProposals = groupVisible
                    .Where(p => string.Equals(p.CourseCode ?? "", code, StringComparison.OrdinalIgnoreCase)
                        && !discardedIds.Contains(p.Id))
                    .OrderByDescending(p => p.SubmittedAt).ToList();
                if (courseProposals.Count == 0) continue;

                courseCards.Add(new StudentCourseCardViewModel
                {
                    CourseCode = code,
                    Members = members,
                    Capacity = cap,
                    Proposals = courseProposals
                });
            }
        }

        // Section lists. Archived proposals are the same records, preserved permanently once approved.
        // Discarded alternatives of a selected or approved proposal are hidden from active work.
        ViewBag.StudentCourseCards = courseCards
            .OrderBy(c => c.Members.FirstOrDefault()?.FullName)
            .ThenBy(c => c.CourseCode).ToList();
        ViewBag.EditableProposalIds = editableIds;
        ViewBag.ActiveProposals = visible
            .Where(p => !p.IsArchived && p.Status != ProposalStatus.RevisionRequested && !discardedIds.Contains(p.Id))
            .OrderByDescending(p => p.SubmittedAt).ToList();
        ViewBag.ResubmitProposals = visible
            .Where(p => !discardedIds.Contains(p.Id) && (p.Status == ProposalStatus.RevisionRequested || p.CanResubmitAfterApproval))
            .OrderByDescending(p => p.SubmittedAt).ToList();
        ViewBag.ArchivedProposals = visible
            .Where(p => p.IsArchived)
            .OrderByDescending(p => p.ArchivedAt).ToList();
        return View(visible);
    }

    // The standalone checker reads the archive and returns its result without saving a proposal.
    [HttpGet]
    public IActionResult Checker() => View();

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(22_020_096), RequestFormLimits(MultipartBodyLengthLimit = 22_020_096)]
    public async Task<IActionResult> CheckPaper([FromForm] PaperCheckerRequest model)
    {
        if (string.IsNullOrWhiteSpace(model.Title))
            return BadRequest(new { message = "Enter a paper title." });
        if (model.Title.Trim().Length > 250)
            return BadRequest(new { message = "The title must be 250 characters or fewer." });
        if (string.IsNullOrWhiteSpace(model.Abstract))
            return BadRequest(new { message = "Enter your brief summary." });
        if (model.Document == null || model.Document.Length == 0)
            return BadRequest(new { message = "Upload a PDF or DOCX file before checking." });
        if (model.Document.Length > MaxFileSize)
            return BadRequest(new { message = "The file is larger than 20 MB." });

        if (!IsAllowedDocument(model.Document, out var formatError))
            return BadRequest(new { message = formatError });

        try
        {
            var text = await _pdf.ExtractForCheckAsync(model.Document);
            var result = await _sim.CheckPaperAsync(model.Title.Trim(), model.Abstract, text);
            var limits = SimilarityLimits.CreateSettings();

            return Json(new PaperCheckerResultViewModel
            {
                TitlePercent = result.TitlePercent,
                AbstractPercent = result.AbstractPercent,
                PdfPercent = result.PdfPercent,
                TitleThreshold = limits.TitleThreshold,
                AbstractThreshold = limits.AbstractThreshold,
                PdfThreshold = limits.PdfThreshold,
                TitleFlagged = result.TitleFlagged,
                AbstractFlagged = result.AbstractFlagged,
                PdfFlagged = result.PdfFlagged,
                Matches = result.Matches.Select(match => new PaperMatchViewModel
                {
                    Title = match.MatchedTitle,
                    ArchivePaperId = match.ArchivePaperId,
                    IsRepository = match.IsRepository,
                    TitlePercent = match.TitlePercent,
                    AbstractPercent = match.AbstractPercent,
                    PdfPercent = match.PdfPercent
                }).ToList()
            });
        }
        catch (InvalidDataException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            // Never let an unexpected PDF/DOCX parser failure take the request down without a response.
            _logger.LogError(ex, "Paper check failed for a student upload.");
            return StatusCode(500, new { message = "The file could not be checked. Make sure it is a valid PDF or DOCX, then try again." });
        }
    }

    // ---------- Submit a new proposal (course code decides the reviewer and the counter) ----------
    [HttpGet]
    public async Task<IActionResult> Submit(string? title, string? abstractText, string? coAuthorIds, string? courseCode)
    {
        var studentId = User.GetUserId();
        var myIdNumber = await _db.Users.Where(u => u.Id == studentId).Select(u => u.IdNumber).FirstAsync();
        var (coAuthors, error) = await FindCoAuthorsAsync(coAuthorIds, myIdNumber);
        var courses = await LoadCoursesAsync();
        var selectedCourse = courses.FirstOrDefault(c => string.Equals(c.Code, courseCode, StringComparison.OrdinalIgnoreCase))
            ?? courses.FirstOrDefault();
        var model = new SubmitProposalViewModel
        {
            Title = title ?? "",
            Abstract = abstractText,
            CoAuthorIds = string.Join(", ", coAuthors.Select(a => a.IdNumber)),
            SelectedMembers = ToSelectedMembers(coAuthors),
            Courses = courses,
            CourseCode = selectedCourse?.Code,
            FacultyId = selectedCourse?.FacultyId ?? 0
        };
        if (error != null) ModelState.AddModelError(nameof(model.CoAuthorIds), error);
        await SetGroupSubmissionCountAsync(model, coAuthors, studentId, model.CourseCode);
        return View(model);
    }

    // Shared by the Submit GET and every failed POST path: one capacity contract for the V2 UI.
    private async Task SetGroupSubmissionCountAsync(SubmitProposalViewModel model,
        IReadOnlyCollection<User> coAuthors, int studentId, string? courseCode)
    {
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == studentId);
        model.Capacity = ProposalGrouping.CapacityFor(
            await GroupProposalsAsync(new[] { me }.Concat(coAuthors), studentId), courseCode);
        ViewBag.Capacity = model.Capacity;
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> Submit(SubmitProposalViewModel model)
    {
        ValidateDocument(model);
        var courses = await LoadCoursesAsync();
        model.Courses = courses;
        var course = courses.FirstOrDefault(c => string.Equals(c.Code, model.CourseCode?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (course == null)
            ModelState.AddModelError(nameof(model.CourseCode), "Choose a valid course code.");
        else
            model.FacultyId = course.FacultyId;   // the reviewer is the faculty assigned to the course

        var studentId = User.GetUserId();
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == studentId);
        var (coAuthors, coError) = await FindCoAuthorsAsync(model.CoAuthorIds, me.IdNumber);
        model.SelectedMembers = ToSelectedMembers(coAuthors);
        if (coError != null)
            ModelState.AddModelError(nameof(model.CoAuthorIds), coError);

        var group = await GroupProposalsAsync(new[] { me }.Concat(coAuthors), studentId);
        if (coError == null && course != null && ProposalGrouping.CourseLimitReached(group, course.Code))
            ModelState.AddModelError(nameof(model.CoAuthorIds),
                $"This research group has reached the three-proposal limit for {course.Code}.");

        if (!ModelState.IsValid)
        {
            model.Capacity = ProposalGrouping.CapacityFor(group, course?.Code ?? model.CourseCode);
            ViewBag.Capacity = model.Capacity;
            return View(model);
        }

        string storedName, text;
        PaperCheckResult result;
        try
        {
            (storedName, text) = await _pdf.SaveAndExtractAsync(model.PdfFile!);
            result = await _sim.CheckPaperAsync(model.Title, model.Abstract, text);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError(nameof(model.PdfFile), ex.Message);
            await SetGroupSubmissionCountAsync(model, coAuthors, studentId, course!.Code);
            return View(model);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Submit for Review failed while processing a document.");
            ModelState.AddModelError(nameof(model.PdfFile), "The document could not be checked. Try again or upload a different file.");
            await SetGroupSubmissionCountAsync(model, coAuthors, studentId, course!.Code);
            return View(model);
        }

        var title = model.Title.Trim();

        // Recalculate capacity from the database immediately before saving, so two tabs or a repeated
        // click cannot create a fourth proposal for the same group and course code.
        var latestGroup = await GroupProposalsAsync(new[] { me }.Concat(coAuthors), studentId);
        if (ProposalGrouping.CourseLimitReached(latestGroup, course!.Code))
        {
            _pdf.Delete(storedName);
            ModelState.AddModelError(nameof(model.CoAuthorIds),
                $"This research group has reached the three-proposal limit for {course.Code}.");
            model.Capacity = ProposalGrouping.CapacityFor(latestGroup, course.Code);
            ViewBag.Capacity = model.Capacity;
            return View(model);
        }

        // Repeated clicks for the same proposal are ignored instead of saving a duplicate.
        if (latestGroup.Any(p => p.StudentId == studentId
                && string.Equals(p.Title, title, StringComparison.OrdinalIgnoreCase)
                && (DateTime.Now - p.SubmittedAt).TotalSeconds < 20))
        {
            _pdf.Delete(storedName);
            TempData["Info"] = "This proposal was already submitted.";
            return RedirectToAction(nameof(Index));
        }

        var proposal = new Proposal
        {
            Title = title,
            Abstract = model.Abstract,
            FileName = storedName,
            ExtractedText = text,
            CourseCode = course.Code,
            CountsTowardLimit = true,
            CommentsResolved = true,
            Version = 1,
            StudentId = studentId,
            CoAuthors = coAuthors,
            FacultyId = course.FacultyId,
            AdviserStatus = RequestStatus.Accepted,
            TitlePercent = result.TitlePercent,
            AbstractPercent = result.AbstractPercent,
            PdfPercent = result.PdfPercent,
            FlagTitle = result.TitleFlagged,
            FlagAbstract = result.AbstractFlagged,
            FlagPdf = result.PdfFlagged,
            // A flagged proposal still goes to the adviser, who examines it manually
            Status = result.IsFlagged ? ProposalStatus.Flagged : ProposalStatus.Passed,
            SubmittedAt = DateTime.Now,
            Matches = result.Matches
        };
        _db.Proposals.Add(proposal);
        await _db.SaveChangesAsync();

        TempData["ClearDraftKey"] = $"pupaper.submitDraft.{studentId}";   // the saved draft is no longer needed
        TempData["ClearReviewFileStudentId"] = studentId.ToString();
        TempData["Success"] = $"Your proposal was submitted to {course.FacultyName} for {course.Code}.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Edit and resubmit (revision request, rejected group, or approved with comments) ----------
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var proposal = await LoadEditableAsync(id);
        if (proposal == null) return NotFound();

        var capacity = await PrepareEditAsync(proposal);
        var courses = await LoadCoursesAsync();
        return View("Submit", new SubmitProposalViewModel
        {
            Title = proposal.Title,
            Abstract = proposal.Abstract,
            CoAuthorIds = string.Join(", ", proposal.CoAuthors.Select(c => c.IdNumber)),
            CourseCode = proposal.CourseCode,
            FacultyId = proposal.FacultyId,
            Courses = courses,
            SelectedMembers = ToSelectedMembers(proposal.CoAuthors),
            Capacity = capacity
        });
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> Edit(int id, SubmitProposalViewModel model)
    {
        var proposal = await LoadEditableAsync(id);
        if (proposal == null) return NotFound();

        var courses = await LoadCoursesAsync();
        model.Courses = courses;
        // The course code of an existing proposal is fixed; only legacy records without one may choose it.
        if (string.IsNullOrWhiteSpace(proposal.CourseCode))
        {
            var chosen = courses.FirstOrDefault(c => string.Equals(c.Code, model.CourseCode?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen == null)
                ModelState.AddModelError(nameof(model.CourseCode), "Choose a valid course code.");
            else
            {
                proposal.CourseCode = chosen.Code;
                proposal.FacultyId = chosen.FacultyId;
            }
        }
        else
        {
            model.CourseCode = proposal.CourseCode;
        }

        ValidateDocument(model);
        var (coAuthors, coError) = await FindCoAuthorsAsync(model.CoAuthorIds, proposal.Student!.IdNumber);
        model.SelectedMembers = ToSelectedMembers(coAuthors);
        if (coError != null)
            ModelState.AddModelError(nameof(model.CoAuthorIds), coError);

        // Moving a proposal into another group must not push that group past the three-proposal limit for this course.
        if (coError == null)
        {
            var newMembers = new[] { proposal.Student! }.Concat(coAuthors).ToList();
            if (GroupSignature(newMembers) != GroupSignature(proposal.GetAuthors()))
            {
                var newGroup = await GroupProposalsAsync(newMembers, proposal.StudentId);
                if (ProposalGrouping.CourseLimitReached(newGroup, proposal.CourseCode))
                    ModelState.AddModelError(nameof(model.CoAuthorIds),
                        $"This research group has reached the three-proposal limit for {proposal.CourseCode}.");
            }
        }

        if (!ModelState.IsValid)
        {
            model.Capacity = await PrepareEditAsync(proposal);
            return View("Submit", model);
        }

        string storedName, text;
        PaperCheckResult result;
        try
        {
            (storedName, text) = await _pdf.SaveAndExtractAsync(model.PdfFile!);
            result = await _sim.CheckPaperAsync(model.Title, model.Abstract, text);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError(nameof(model.PdfFile), ex.Message);
            model.Capacity = await PrepareEditAsync(proposal);
            return View("Submit", model);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Edit and resubmit failed while processing document {ProposalId}.", id);
            ModelState.AddModelError(nameof(model.PdfFile), "The document could not be checked. Try again or upload a different file.");
            model.Capacity = await PrepareEditAsync(proposal);
            return View("Submit", model);
        }

        // Recheck the limit immediately before saving when the member set changed.
        var latestMembers = new[] { proposal.Student! }.Concat(coAuthors).ToList();
        if (GroupSignature(latestMembers) != GroupSignature(proposal.GetAuthors()))
        {
            var latestGroup = await GroupProposalsAsync(latestMembers, proposal.StudentId);
            if (ProposalGrouping.CourseLimitReached(latestGroup, proposal.CourseCode))
            {
                _pdf.Delete(storedName);
                ModelState.AddModelError(nameof(model.CoAuthorIds),
                    $"This research group has reached the three-proposal limit for {proposal.CourseCode}.");
                model.Capacity = await PrepareEditAsync(proposal);
                return View("Submit", model);
            }
        }

        // Preserve the previous version and its review history. The old file stays on disk.
        _db.ProposalVersions.Add(new ProposalVersion
        {
            ProposalId = proposal.Id,
            VersionNumber = proposal.Version,
            Title = proposal.Title,
            Abstract = proposal.Abstract,
            FileName = proposal.FileName,
            Status = proposal.Status,
            FacultyComment = proposal.FacultyComment,
            ExaminationFinding = proposal.ExaminationFinding,
            SubmittedAt = proposal.SubmittedAt
        });

        var wasApproved = proposal.Status == ProposalStatus.Approved || proposal.ArchivedAt != null;
        var wasResubmitted = proposal.Status == ProposalStatus.Resubmitted
            || proposal.Status == ProposalStatus.RevisionRequested;

        proposal.Title = model.Title.Trim();
        proposal.Abstract = model.Abstract;
        proposal.FileName = storedName;
        proposal.ExtractedText = text;
        proposal.TitlePercent = result.TitlePercent;
        proposal.AbstractPercent = result.AbstractPercent;
        proposal.PdfPercent = result.PdfPercent;
        proposal.FlagTitle = result.TitleFlagged;
        proposal.FlagAbstract = result.AbstractFlagged;
        proposal.FlagPdf = result.PdfFlagged;
        proposal.ExaminationFinding = null;   // the new version gets a new examination
        proposal.SubmittedAt = DateTime.Now;
        proposal.Version += 1;
        // A corrected version returned for re-evaluation always stays in the Re-evaluation flow.
        // It still requires manual examination when its similarity result is flagged.
        proposal.Status = (wasApproved || wasResubmitted)
            ? ProposalStatus.Resubmitted
            : (result.IsFlagged ? ProposalStatus.Flagged : ProposalStatus.Passed);

        // The same assigned adviser (course faculty) reviews the corrected version
        if (string.IsNullOrWhiteSpace(proposal.CourseCode))
        {
            var course = courses.FirstOrDefault(c => c.Code == model.CourseCode);
            if (course != null) proposal.FacultyId = course.FacultyId;
        }
        proposal.AdviserStatus = RequestStatus.Accepted;

        proposal.CoAuthors.Clear();
        proposal.CoAuthors.AddRange(coAuthors);

        _db.SimilarityMatches.RemoveRange(proposal.Matches);
        proposal.Matches = result.Matches;

        await _db.SaveChangesAsync();

        TempData["ClearDraftKey"] = $"pupaper.editDraft.{proposal.StudentId}.{proposal.Id}";
        TempData["ClearReviewFileStudentId"] = proposal.StudentId.ToString();
        TempData["Success"] = wasApproved
            ? "Your corrected proposal was sent back to the same adviser for re-evaluation."
            : "Your revised proposal was submitted to your adviser.";
        return RedirectToAction(nameof(Index));
    }

    // Shows the three similarity checks, review history, versions and the closest papers of one proposal
    public async Task<IActionResult> Result(int id)
    {
        var studentId = User.GetUserId();
        var proposal = await _db.Proposals
            .Include(p => p.Matches).Include(p => p.Faculty).Include(p => p.Student).Include(p => p.CoAuthors)
            .Include(p => p.Versions).Include(p => p.Reviews).ThenInclude(r => r.Adviser)
            .FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted && (p.StudentId == studentId || p.CoAuthors.Any(c => c.Id == studentId)));
        if (proposal == null) return NotFound();

        var all = await AllGroupProposalsAsync();
        var group = ProposalGrouping.GroupForProposal(all, proposal);
        var capacity = ProposalGrouping.CapacityFor(group, proposal.CourseCode);
        var canEdit = proposal.StudentId == studentId
            && !ProposalGrouping.IsDiscarded(proposal, all)
            && ((proposal.Status == ProposalStatus.Approved && proposal.HasUnresolvedComments)
                || proposal.Status == ProposalStatus.RevisionRequested);
        ViewBag.CanEdit = canEdit;
        ViewBag.Capacity = capacity;
        ViewBag.Limits = SimilarityLimits.CreateSettings();
        ViewBag.Course = await _db.Courses.AsNoTracking().Include(c => c.Faculty)
            .FirstOrDefaultAsync(c => c.Code == proposal.CourseCode);
        return View(proposal);
    }

    // ---------- Delete a draft the student no longer needs ----------
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteDraft(int id)
    {
        var proposal = await LoadEditableAsync(id);   // main author only, and never an approved or under-review proposal
        if (proposal == null) return NotFound();

        var fileName = proposal.FileName;
        TempData["ClearDraftKey"] = $"pupaper.editDraft.{proposal.StudentId}.{proposal.Id}";

        _db.Proposals.Remove(proposal);   // its matches and co-author links go with it
        await _db.SaveChangesAsync();
        _pdf.Delete(fileName);

        TempData["Success"] = "The draft was deleted.";
        return RedirectToAction(nameof(Index));
    }

    // ---------- Title uniqueness check ----------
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

    // ---------- Suggestions while searching for proposal group members ----------
    [HttpGet]
    public async Task<IActionResult> FindStudents(string? term)
    {
        term = (term ?? "").Trim().ToUpperInvariant();
        if (term.Length < 2) return Json(new List<object>());

        var me = User.GetUserId();
        var students = await _db.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Student && !u.IsDeleted && u.Id != me
                && (u.IdNumber.Contains(term) || u.FullName.ToUpper().Contains(term)))
            .OrderBy(u => u.FullName).ThenBy(u => u.IdNumber).Take(8)
            .Select(u => new { u.IdNumber, u.FullName })
            .ToListAsync();
        return Json(students);
    }

    // ---------- Search the capstone repository (finished papers only) ----------
    public async Task<IActionResult> Repository(string? q, string? source, int? yearFrom, int? yearTo)
    {
        var page = new RepositoryPageViewModel
        {
            Query = q,
            Source = NormalizeSource(source),
            YearFrom = NormalizeYear(yearFrom),
            YearTo = NormalizeYear(yearTo),
            CanUploadFinishedPaper = true
        };
        return View(await _repo.SearchPageAsync(page));
    }

    // ---------- V2: repository paper details (same layout as Guest Mode) ----------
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
            BackController = "Student",
            BackAction = nameof(Repository),
            ViewPdfAction = nameof(DocumentController.ViewRepository),
            DownloadPdfAction = nameof(DocumentController.DownloadRepository)
        });
    }

    // ---------- V2: upload a FINAL complete paper to the public repository ----------
    [HttpGet]
    public async Task<IActionResult> UploadFinishedPaper()
    {
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == User.GetUserId());
        return View(new ArchiveViewModel { Authors = me.FullName, Year = DateTime.Now.Year });
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(30_000_000)]
    public async Task<IActionResult> UploadFinishedPaper(ArchiveViewModel model)
    {
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == User.GetUserId());
        var (coAuthors, coError) = await FindCoAuthorsAsync(model.CoAuthorIds, me.IdNumber);
        model.SelectedMembers = ToSelectedMembers(coAuthors);
        if (coError != null)
            ModelState.AddModelError(nameof(model.CoAuthorIds), coError);

        var fileError = _archive.ValidatePdf(model.PdfFile);
        if (fileError != null)
            ModelState.AddModelError(nameof(model.PdfFile), fileError);

        // Duplicate detection: warn, show matched papers, but never block the upload.
        var duplicates = await _sim.FindRepositoryDuplicatesAsync(model.Title ?? "", model.Abstract);
        model.DuplicateMatches = duplicates;
        model.DuplicateWarningShown = duplicates.Count > 0;

        if (!ModelState.IsValid) return View(model);

        if (duplicates.Count > 0 && !model.DuplicateAcknowledged)
        {
            ModelState.AddModelError("", "Possible duplicate papers were found. Review the warning and confirm that you still want to upload.");
            return View(model);
        }

        var authors = string.Join(", ", new[] { me }.Concat(coAuthors).Select(u => u.FullName));
        var finalTitle = (model.Title ?? "").Trim();
        try
        {
            // ProposalId stays null: this is a finished paper, not a student proposal.
            await _archive.AddPaperAsync(finalTitle, authors, model.Year,
                model.Abstract, model.PdfFile!, proposalId: null,
                submittedById: me.Id, groupSignature: ProposalGrouping.MemberSignature(new[] { me }.Concat(coAuthors)),
                courseCode: null);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError(nameof(model.PdfFile), ex.Message);
            return View(model);
        }

        TempData["Success"] = $"\"{finalTitle}\" was added to the Capstone Repository.";
        return RedirectToAction(nameof(Repository));
    }

    // JSON duplicate check used by the final paper upload page before submitting
    [HttpGet]
    public async Task<IActionResult> CheckFinalPaperDuplicate(string? title, string? abstractText)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(abstractText))
            return Json(new List<object>());
        var matches = await _sim.FindRepositoryDuplicatesAsync(title ?? "", abstractText);
        return Json(matches.Select(m => new
        {
            title = m.Title,
            archivePaperId = m.ArchivePaperId,
            titlePercent = m.TitlePercent,
            abstractPercent = m.AbstractPercent
        }));
    }

    // ---------- V2 student profile ----------
    public async Task<IActionResult> Profile()
    {
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == User.GetUserId());
        return View(me);
    }

    // ---------- V2 proposal notifications (records created by faculty actions) ----------
    public async Task<IActionResult> Notifications()
    {
        var studentId = User.GetUserId();
        var notes = await _db.ProposalNotifications.AsNoTracking()
            .Where(n => n.RecipientUserId == studentId)
            .OrderByDescending(n => n.CreatedAt).ToListAsync();
        ViewBag.UnreadCount = notes.Count(n => !n.IsRead);
        return View(notes);
    }

    public async Task<IActionResult> NotificationDetails(int id)
    {
        var studentId = User.GetUserId();
        var note = await _db.ProposalNotifications.AsNoTracking()
            .FirstOrDefaultAsync(n => n.Id == id && n.RecipientUserId == studentId);
        if (note == null) return NotFound();
        return View(note);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkNotificationRead(int id, string? returnUrl)
    {
        var studentId = User.GetUserId();
        var note = await _db.ProposalNotifications
            .FirstOrDefaultAsync(n => n.Id == id && n.RecipientUserId == studentId);
        if (note == null) return NotFound();

        if (!note.IsRead)
        {
            note.IsRead = true;
            await _db.SaveChangesAsync();
        }
        return LocalRedirectIfSafe(returnUrl, nameof(Notifications));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllNotificationsRead()
    {
        var studentId = User.GetUserId();
        var unread = await _db.ProposalNotifications
            .Where(n => n.RecipientUserId == studentId && !n.IsRead).ToListAsync();
        foreach (var note in unread) note.IsRead = true;
        if (unread.Count > 0) await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Notifications));
    }

    [HttpGet]
    public async Task<IActionResult> ProposalGroupCount(string? coAuthorIds, string? courseCode)
    {
        var studentId = User.GetUserId();
        var me = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == studentId);
        var (coAuthors, error) = await FindCoAuthorsAsync(coAuthorIds, me.IdNumber);
        if (error != null) return BadRequest(new { message = error });

        var capacity = ProposalGrouping.CapacityFor(
            await GroupProposalsAsync(new[] { me }.Concat(coAuthors), studentId), courseCode);
        return Json(new
        {
            capacity.CourseCode,
            capacity.Count,
            capacity.Limit,
            capacity.Remaining,
            capacity.AtLimit,
            capacity.AllRejected,
            capacity.HasApproved,
            capacity.CanSubmitNew,
            capacity.CanResubmit,
            message = capacity.Message
        });
    }

    // ---------- helpers ----------
    private void ValidateDocument(SubmitProposalViewModel model)
    {
        if (model.PdfFile == null || model.PdfFile.Length == 0)
            ModelState.AddModelError(nameof(model.PdfFile), "Please choose a PDF or DOCX file.");
        else if (!IsAllowedDocument(model.PdfFile, out var formatError))
            ModelState.AddModelError(nameof(model.PdfFile), formatError);
        else if (model.PdfFile.Length > MaxFileSize)
            ModelState.AddModelError(nameof(model.PdfFile), "The file is larger than 20 MB.");
    }

    // Turns "ID1, ID2" into student accounts; returns an error message when something is wrong
    private async Task<(List<User> CoAuthors, string? Error)> FindCoAuthorsAsync(string? ids, string myIdNumber)
    {
        var requested = (ids ?? "")
            .Split(new[] { ',', ';', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(IdNumberRules.Normalize)
            .Where(x => x != myIdNumber)
            .Distinct()
            .ToList();

        if (requested.Count > MaxCoAuthors)
            return (new List<User>(), $"You can add up to {MaxCoAuthors} co-authors.");
        if (requested.Count == 0)
            return (new List<User>(), null);

        var found = await _db.Users
            .Where(u => requested.Contains(u.IdNumber) && u.Role == UserRole.Student && !u.IsDeleted)
            .ToListAsync();

        var missing = requested.Except(found.Select(u => u.IdNumber)).ToList();
        if (missing.Count > 0)
            return (found, $"No student account found for: {string.Join(", ", missing)}. Co-authors need an account made by the admin.");

        return (found, null);
    }

    private static List<SelectedMemberViewModel> ToSelectedMembers(IEnumerable<User> users) =>
        users.Select(user => new SelectedMemberViewModel
        {
            IdNumber = user.IdNumber,
            FullName = user.FullName
        }).ToList();

    // The member-set signature used only to detect whether an edit changed the member set.
    private static string GroupSignature(IEnumerable<User> users) =>
        ProposalGrouping.MemberSignature(users);

    // All non-deleted proposals with authors loaded, so group identity always uses stable student IDs.
    private Task<List<Proposal>> AllGroupProposalsAsync() =>
        _db.Proposals
            .Include(proposal => proposal.Student)
            .Include(proposal => proposal.CoAuthors)
            .Where(proposal => !proposal.IsDeleted)
            .ToListAsync();

    // The consolidated group for a submission/edit: same member set or same submitting student,
    // expanded transitively. Every proposal record stays separate.
    private async Task<List<Proposal>> GroupProposalsAsync(IEnumerable<User> members, int submitterId)
    {
        var all = await AllGroupProposalsAsync();
        return ProposalGrouping.GroupForSubmission(all, members.Select(m => m.Id), submitterId);
    }

    private static string NormalizeSource(string? source) => source?.ToLowerInvariant() switch
    {
        "archive" => "archive",
        _ => "all"
    };

    private static int? NormalizeYear(int? year) =>
        year.HasValue && year.Value >= 1900 && year.Value <= 2100 ? year.Value : null;

    private IActionResult LocalRedirectIfSafe(string? returnUrl, string fallbackAction) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? Redirect(returnUrl)
            : RedirectToAction(fallbackAction);

    private static bool IsAllowedDocument(IFormFile file, out string error)
    {
        var extension = Path.GetExtension(file.FileName);
        var isPdf = extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
        var isDocx = extension.Equals(".docx", StringComparison.OrdinalIgnoreCase);
        if (!isPdf && !isDocx)
        {
            error = "Upload a PDF or DOCX file.";
            return false;
        }

        // Content type is advisory (browsers can send octet-stream), but an obviously wrong MIME type
        // is rejected before the parser is invoked. Real content is verified while extracting text.
        var mime = (file.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var validMime = mime.Length == 0 || mime == "application/octet-stream"
            || (isPdf && mime is "application/pdf" or "application/x-pdf")
            || (isDocx && mime == "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        if (!validMime)
        {
            error = isPdf ? "Upload a valid PDF file." : "Upload a valid DOCX file.";
            return false;
        }

        error = "";
        return true;
    }

    // Only the main author can edit.
    // - An approved proposal with an open adviser comment can be resubmitted for re-evaluation.
    // - A rejected proposal can be resubmitted only when ALL proposals of the group are rejected.
    private async Task<Proposal?> LoadEditableAsync(int id)
    {
        var studentId = User.GetUserId();
        var proposal = await _db.Proposals
            .Include(p => p.Student).Include(p => p.CoAuthors).Include(p => p.Matches)
            .FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted && p.StudentId == studentId);
        if (proposal == null) return null;

        // A discarded alternative cannot be edited or resubmitted.
        var all = await AllGroupProposalsAsync();
        if (ProposalGrouping.IsDiscarded(proposal, all)) return null;

        if (proposal.Status == ProposalStatus.Approved)
            return proposal.HasUnresolvedComments ? proposal : null;

        if (proposal.Status == ProposalStatus.Resubmitted) return null;

        var group = await GroupProposalsAsync(proposal.GetAuthors(), proposal.StudentId);
        var capacity = ProposalGrouping.CapacityFor(group, proposal.CourseCode);

        // The selected proposal for revision is always editable by its main author.
        if (proposal.Status == ProposalStatus.RevisionRequested)
            return proposal;

        // Legacy declined requests
        if (ProposalGrouping.IsAdviserRejection(proposal))
            return capacity.CanResubmit ? proposal : null;

        return null;
    }

    private async Task<GroupCapacityViewModel> PrepareEditAsync(Proposal proposal)
    {
        await LoadCoursesAsync();
        ViewBag.Editing = proposal;
        ViewBag.Limits = SimilarityLimits.CreateSettings();
        var capacity = ProposalGrouping.CapacityFor(
            await GroupProposalsAsync(proposal.GetAuthors(), proposal.StudentId), proposal.CourseCode);
        ViewBag.Capacity = capacity;
        return capacity;
    }

    private async Task<List<CourseOptionViewModel>> LoadCoursesAsync()
    {
        var courses = await _db.Courses.AsNoTracking().Include(c => c.Faculty)
            .Where(c => c.Faculty != null && !c.Faculty.IsDeleted)
            .OrderBy(c => c.Code).ToListAsync();
        var options = courses.Select(c => new CourseOptionViewModel
        {
            Code = c.Code,
            Title = c.Title,
            FacultyId = c.FacultyId,
            FacultyName = c.Faculty?.FullName ?? "Faculty adviser"
        }).ToList();
        ViewBag.Faculty = await _db.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Faculty && !u.IsDeleted).OrderBy(u => u.FullName).ToListAsync();
        ViewBag.Courses = options;
        return options;
    }
}
