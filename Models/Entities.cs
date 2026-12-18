using System.ComponentModel.DataAnnotations;

namespace PUPaperTracker.Models;

public enum UserRole { Student, Faculty, Admin }

// Passed = all three checks are within their limits
// Flagged = at least one check is above its limit, so the adviser must examine it manually
public enum ProposalStatus { Passed, Flagged, Approved, RevisionRequested, Resubmitted }

public enum RequestStatus { Pending, Accepted, Rejected }

// What the adviser / panelist can conclude after manually examining a flagged proposal
public static class ExaminationFindings
{
    public const string TechnicalTerms = "Common technical terms";
    public const string AcademicExpressions = "Standard academic expressions";
    public const string ProperlyCited = "Properly cited material";
    public const string Copied = "Substantial copied content";

    public static readonly string[] All = { TechnicalTerms, AcademicExpressions, ProperlyCited, Copied };
}

public class User
{
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string FullName { get; set; } = "";

    // The login name: student number or staff ID, always UPPERCASE (e.g. 202609786MN0)
    [Required]
    public string IdNumber { get; set; } = "";

    [Required]
    public string Email { get; set; } = "";

    public string PasswordHash { get; set; } = "";

    // True for new or reset accounts: the user must choose their own password first
    public bool MustChangePassword { get; set; }

    // Login protection: 5 wrong passwords in a row lock the account for 1 hour
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEnd { get; set; }

    // Forgot-password link: only a hash of the token is stored, and the link expires after 30 minutes
    public string? PasswordResetTokenHash { get; set; }
    public DateTime? PasswordResetExpires { get; set; }

    // "Deleted" accounts sit in the Deleted users list until the admin restores or permanently removes them
    public bool IsDeleted { get; set; }

    // V2: false for a student record that has not finished Sign Up (no password yet, webmail not confirmed by OTP).
    // Defaults to true so accounts made by the admin and the seeded admin / faculty keep working as before.
    public bool IsEmailVerified { get; set; } = true;

    public UserRole Role { get; set; }
}

// A course subject. The faculty member assigned to the course is the reviewer of its proposals.
public class Course
{
    public int Id { get; set; }

    [Required, StringLength(20)]
    public string Code { get; set; } = "";

    [Required, StringLength(150)]
    public string Title { get; set; } = "";

    public int FacultyId { get; set; }
    public User? Faculty { get; set; }
}

public class Proposal
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string? Abstract { get; set; }
    public string FileName { get; set; } = "";
    public string ExtractedText { get; set; } = "";

    // The course code this proposal is submitted for. The submission limit is per group AND course code.
    public string CourseCode { get; set; } = "";

    // False after the submission counter for this group and course code is reset
    public bool CountsTowardLimit { get; set; } = true;

    // The title, the abstract and the full manuscript (PDF) are checked separately.
    // Each value is the highest similarity (0-100) found against any paper in the historical archive.
    public double TitlePercent { get; set; }
    public double AbstractPercent { get; set; }
    public double PdfPercent { get; set; }

    // True when that check was above its maximum allowed similarity (decided when the proposal was checked)
    public bool FlagTitle { get; set; }
    public bool FlagAbstract { get; set; }
    public bool FlagPdf { get; set; }

    public bool IsFlagged => FlagTitle || FlagAbstract || FlagPdf;

    public ProposalStatus Status { get; set; }

    // Hidden from students and advisers while its approved title sits in the admin's Deleted titles list
    public bool IsDeleted { get; set; }

    public string? FacultyComment { get; set; }

    // True when there is no open adviser comment. Resubmitting an approved proposal with an open comment
    // starts the Re-evaluate flow until the adviser confirms that no further corrections are needed.
    public bool CommentsResolved { get; set; } = true;

    // Set when the proposal is first approved. The same record stays in Archived Proposals permanently.
    public DateTime? ArchivedAt { get; set; }

    // Current version of the proposal (increases on every resubmission)
    public int Version { get; set; } = 1;

    // The adviser's conclusion after manually examining a flagged proposal (see ExaminationFindings)
    public string? ExaminationFinding { get; set; }

    public DateTime SubmittedAt { get; set; }

    public int StudentId { get; set; }
    public User? Student { get; set; }

    // Other students who wrote the paper together with the student above
    public List<User> CoAuthors { get; set; } = new();

    // The submitting student first, then the co-authors
    public List<User> GetAuthors()
    {
        var authors = new List<User>();
        if (Student != null) authors.Add(Student);
        authors.AddRange(CoAuthors);
        return authors;
    }

    // The main author may edit and resubmit until an adviser approves the title
    public bool CanBeRevised =>
        Status == ProposalStatus.RevisionRequested
        || ((Status == ProposalStatus.Passed || Status == ProposalStatus.Flagged) && AdviserStatus == RequestStatus.Rejected)
        || (Status == ProposalStatus.Approved && HasUnresolvedComments);

    // An approved proposal that still has an adviser comment may be resubmitted for re-evaluation
    public bool CanResubmitAfterApproval => Status == ProposalStatus.Approved && HasUnresolvedComments;

    // True when the adviser left a comment that the student has not yet addressed
    public bool HasUnresolvedComments => !CommentsResolved && !string.IsNullOrWhiteSpace(FacultyComment);

    public bool IsArchived => ArchivedAt != null;

    // The adviser / panelist chosen by the student when submitting
    public int FacultyId { get; set; }
    public User? Faculty { get; set; }

    // Kept for compatibility. Proposals are routed to the course adviser and no accept/decline step is used.
    public RequestStatus AdviserStatus { get; set; } = RequestStatus.Accepted;

    public List<SimilarityMatch> Matches { get; set; } = new();
    public List<ProposalVersion> Versions { get; set; } = new();
    public List<ProposalReview> Reviews { get; set; } = new();
}

// Snapshot of an older version of a proposal, kept when the student resubmits
public class ProposalVersion
{
    public int Id { get; set; }
    public int ProposalId { get; set; }
    public Proposal? Proposal { get; set; }
    public int VersionNumber { get; set; }
    public string Title { get; set; } = "";
    public string? Abstract { get; set; }
    public string FileName { get; set; } = "";
    public ProposalStatus Status { get; set; }
    public string? FacultyComment { get; set; }
    public string? ExaminationFinding { get; set; }
    public DateTime SubmittedAt { get; set; }
    public DateTime ArchivedAt { get; set; } = DateTime.Now;
}

// One adviser decision (approval or revision request) in the permanent review history
public class ProposalReview
{
    public int Id { get; set; }
    public int ProposalId { get; set; }
    public Proposal? Proposal { get; set; }
    public int AdviserId { get; set; }
    public User? Adviser { get; set; }
    public string Decision { get; set; } = "";   // "Approved" or "Revision requested"
    public string? Comment { get; set; }
    public string? Finding { get; set; }
    public int VersionNumber { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

// Adviser updates are recorded for every author who can access the proposal.
public class ProposalNotification
{
    public int Id { get; set; }
    public int RecipientUserId { get; set; }
    public int ProposalId { get; set; }
    public string ProposalTitle { get; set; } = "";
    public string AdviserName { get; set; } = "";
    public string UpdateText { get; set; } = "";
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsRead { get; set; }
}

// One row of the "closest papers" list shown after a proposal is checked
public class SimilarityMatch
{
    public int Id { get; set; }
    public int ProposalId { get; set; }
    public string MatchedTitle { get; set; } = "";
    public string Source { get; set; } = "";   // "Archive" or "Approved proposal"

    // The actual archive record this match points to (stable record id, not just the title text)
    public int? ArchivePaperId { get; set; }

    // True when the linked archive record is a finished repository paper that can be opened
    public bool IsRepository { get; set; }

    public double TitlePercent { get; set; }      // how close the titles are
    public double AbstractPercent { get; set; }   // how much of the abstract appears in the paper's abstract
    public double PdfPercent { get; set; }        // how much of the PDF text appears in the paper's text

    public bool TitleFlagged { get; set; }        // above the title limit
    public bool AbstractFlagged { get; set; }     // above the abstract limit
    public bool PdfFlagged { get; set; }          // above the full manuscript limit
}

// The historical archive: papers uploaded by the admin + research titles approved by advisers
public class ArchivePaper
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Authors { get; set; } = "";
    public int Year { get; set; }
    public string? Abstract { get; set; }
    public string FileName { get; set; } = "";
    public string ExtractedText { get; set; } = "";

    // Set when this entry is an approved research title copied in from a proposal
    // (null for papers the admin uploaded)
    public int? ProposalId { get; set; }

    // Final paper upload metadata: the student who submitted it and the research group it belongs to
    public int? SubmittedById { get; set; }
    public string? GroupSignature { get; set; }
    public string? CourseCode { get; set; }

    // "Deleted" titles sit in the Deleted titles list until the admin restores or permanently removes them
    public bool IsDeleted { get; set; }
}

// Single-row table holding the maximum allowed similarity for each check (fixed values in SimilarityLimits)
public class AppSetting
{
    public int Id { get; set; }
    public double TitleThreshold { get; set; } = 45;
    public double AbstractThreshold { get; set; } = 45;
    public double PdfThreshold { get; set; } = 30;
}
