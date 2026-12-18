using PUPaperTracker.Models;

namespace PUPaperTracker.Helpers;

// One place for the consolidated group identity used by the student and adviser workflows.
// Two proposals belong to the same group when:
//   A. they have exactly the same set of student members (order does not matter), or
//   B. they have the same submitting student (including solo proposals).
// Grouping never merges proposal records. Each proposal keeps its own status, history and results.
public static class ProposalGrouping
{
    public const int MaxGroupProposals = 3;
    public const int RequiredRejections = 3;   // kept for compatibility with older labels

    public const string GroupLockedMessage =
        "Your group already has an approved proposal. Further editing and resubmission are no longer available for this proposal.";

    public const string ApprovedProposalMessage =
        "Your proposal has been approved by the Faculty. It is preserved in Archived Proposals.";

    public static IEnumerable<int> MemberIds(Proposal proposal) =>
        proposal.CoAuthors.Select(c => c.Id).Append(proposal.StudentId).Distinct();

    public static string MemberSignature(IEnumerable<int> memberIds) =>
        string.Join(",", memberIds.Distinct().OrderBy(id => id));

    public static string MemberSignature(IEnumerable<User> users) =>
        MemberSignature(users.Select(user => user.Id));

    public static string MemberSignature(Proposal proposal) =>
        MemberSignature(MemberIds(proposal));

    public static bool SameGroup(Proposal a, Proposal b) =>
        a.StudentId == b.StudentId
        || MemberSignature(a) == MemberSignature(b);

    // Groups a list of proposals using a union-find so the "same member set" and "same submitter"
    // rules can connect proposals without ever combining the underlying records.
    public static List<List<Proposal>> BuildGroups(IEnumerable<Proposal> proposals)
    {
        var list = proposals.ToList();
        if (list.Count == 0) return new List<List<Proposal>>();

        var parent = Enumerable.Range(0, list.Count).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        void Union(int x, int y)
        {
            var rx = Find(x);
            var ry = Find(y);
            if (rx != ry) parent[ry] = rx;
        }

        // Condition A: exact same set of student members, order ignored.
        foreach (var sameMembers in list.Select((p, i) => (p, i)).GroupBy(x => MemberSignature(x.p)))
        {
            var first = sameMembers.First().i;
            foreach (var item in sameMembers.Skip(1)) Union(first, item.i);
        }

        // Condition B: same individual submitting student (also covers solo proposals).
        foreach (var sameSubmitter in list.Select((p, i) => (p, i)).GroupBy(x => x.p.StudentId))
        {
            var first = sameSubmitter.First().i;
            foreach (var item in sameSubmitter.Skip(1)) Union(first, item.i);
        }

        return list.Select((proposal, index) => (proposal, root: Find(index)))
            .GroupBy(x => x.root)
            .Select(group => group.Select(x => x.proposal).OrderByDescending(p => p.SubmittedAt).ToList())
            .ToList();
    }

    // The full group that a proposal with these members and this submitting student joins.
    public static List<Proposal> GroupForSubmission(IEnumerable<Proposal> all, IEnumerable<int> memberIds, int submitterId)
    {
        var list = all.ToList();
        var signature = MemberSignature(memberIds);
        var seedIds = list
            .Where(p => p.StudentId == submitterId || MemberSignature(p) == signature)
            .Select(p => p.Id)
            .ToHashSet();
        if (seedIds.Count == 0) return new List<Proposal>();

        return BuildGroups(list)
            .Where(group => group.Any(p => seedIds.Contains(p.Id)))
            .SelectMany(group => group)
            .ToList();
    }

    // The full group of one existing proposal.
    public static List<Proposal> GroupForProposal(IEnumerable<Proposal> all, Proposal target)
    {
        var groups = BuildGroups(all);
        return groups.FirstOrDefault(group => group.Any(p => p.Id == target.Id))
            ?? new List<Proposal> { target };
    }

    // A revision request is the rejection of a proposal. Legacy declined requests still count.
    public static bool IsAdviserRejection(Proposal proposal) =>
        proposal.Status == ProposalStatus.RevisionRequested
        || (proposal.AdviserStatus == RequestStatus.Rejected
            && proposal.Status is not (ProposalStatus.Approved or ProposalStatus.RevisionRequested));

    public static bool GroupHasApproved(IEnumerable<Proposal> group) =>
        group.Any(p => p.Status == ProposalStatus.Approved);

    // Same course code comparison, case-insensitive
    public static bool SameCourse(Proposal proposal, string? courseCode) =>
        !string.IsNullOrWhiteSpace(courseCode)
        && string.Equals(proposal.CourseCode, courseCode.Trim(), StringComparison.OrdinalIgnoreCase);

    // The group's submissions for one course code that still count toward the 3-proposal limit.
    // Archived proposals do not count after the counter was reset.
    public static int CourseSubmissionCount(IEnumerable<Proposal> group, string? courseCode) =>
        group.Count(p => !p.IsDeleted && p.CountsTowardLimit && SameCourse(p, courseCode));

    public static bool CourseLimitReached(IEnumerable<Proposal> group, string? courseCode) =>
        CourseSubmissionCount(group, courseCode) >= MaxGroupProposals;

    // One approved proposal per course code: any other approved proposal for the same course blocks approval.
    public static bool OtherApprovedInCourse(IEnumerable<Proposal> all, int proposalId, string? courseCode) =>
        all.Any(p => p.Id != proposalId && !p.IsDeleted && p.Status == ProposalStatus.Approved
            && SameCourse(p, courseCode));

    // The one proposal of a group and course code that faculty has selected to proceed.
    // Priority: an approved proposal, then a resubmitted corrected version, then a proposal with a
    // revision request (the one with a comment first, then the latest one).
    // When null, all open proposals for that group and course code are still in the active workflow.
    public static Proposal? SelectedProposal(IEnumerable<Proposal> group, string? courseCode)
    {
        var course = group.Where(p => !p.IsDeleted && SameCourse(p, courseCode)).ToList();
        if (course.Count == 0) return null;

        var approved = course.Where(p => p.Status == ProposalStatus.Approved)
            .OrderByDescending(p => p.ArchivedAt ?? p.SubmittedAt).FirstOrDefault();
        if (approved != null) return approved;

        // A corrected version that came back for re-evaluation stays the selected proposal,
        // even when the new version is flagged for manual examination.
        var resubmitted = course.Where(p => p.Status == ProposalStatus.Resubmitted
                || (p.Version > 1 && !p.IsArchived))
            .OrderByDescending(p => p.SubmittedAt).FirstOrDefault();
        if (resubmitted != null) return resubmitted;

        return course.Where(p => p.Status == ProposalStatus.RevisionRequested)
            .OrderByDescending(p => !string.IsNullOrWhiteSpace(p.FacultyComment))
            .ThenByDescending(p => p.SubmittedAt)
            .FirstOrDefault();
    }

    // True when faculty has selected another proposal of the same group and course code, so this
    // alternative is discarded from the active student and faculty interfaces.
    public static bool IsDiscarded(Proposal proposal, IEnumerable<Proposal> group)
    {
        var selected = SelectedProposal(group, proposal.CourseCode);
        return selected != null && selected.Id != proposal.Id;
    }

    // Proposals of one group and course code that are still part of the active workflow.
    public static List<Proposal> ActiveForCourse(IEnumerable<Proposal> group, string? courseCode) =>
        group.Where(p => !p.IsDeleted && SameCourse(p, courseCode) && !IsDiscarded(p, group)).ToList();

    public static GroupCapacityViewModel CapacityFor(IReadOnlyCollection<Proposal> group, string? courseCode = null)
    {
        // When a course code is given, the status summary is scoped to that course code only,
        // so an approved proposal under CS101 never affects the IT201 card of the same group.
        var scoped = string.IsNullOrWhiteSpace(courseCode)
            ? group.Where(p => !p.IsDeleted).ToList()
            : group.Where(p => !p.IsDeleted && SameCourse(p, courseCode)).ToList();
        var hasApproved = scoped.Any(p => p.Status == ProposalStatus.Approved);
        var rejectionCount = scoped.Count(IsAdviserRejection);
        var allRejected = scoped.Count > 0 && !hasApproved
            && scoped.All(p => IsAdviserRejection(p));
        var count = string.IsNullOrWhiteSpace(courseCode)
            ? group.Count(p => !p.IsDeleted && p.CountsTowardLimit)
            : CourseSubmissionCount(group, courseCode);
        return new GroupCapacityViewModel
        {
            CourseCode = courseCode ?? "",
            Count = count,
            RejectionCount = rejectionCount,
            HasApproved = hasApproved,
            AllRejected = allRejected
        };
    }
}
