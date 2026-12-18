using Microsoft.EntityFrameworkCore;
using PUPaperTracker.Data;
using PUPaperTracker.Helpers;

namespace PUPaperTracker.Services;

// One archive paper, prepared once so that comparing is fast.
// Id is the stable archive record id; IsRepository is true for finished repository papers.
public record CachedPaper(int Id, string Title, bool Approved, bool IsRepository, List<string> TitleWords,
                          HashSet<int> AbstractShingles, HashSet<int> TextShingles);

// Keeps the prepared historical archive in memory. Without it, every submission would read the full text
// of every archive paper from the database and cut it into phrases again. The archive is rebuilt
// automatically after Invalidate() is called, which happens whenever the archive changes.
public class ArchiveCache
{
    private readonly SemaphoreSlim _loading = new(1, 1);
    private volatile List<CachedPaper>? _papers;
    private int _version;

    // Call this whenever a paper is added, deleted, restored or approved
    public void Invalidate()
    {
        Interlocked.Increment(ref _version);
        _papers = null;
    }

    public async Task<List<CachedPaper>> GetAsync(AppDbContext db)
    {
        var current = _papers;
        if (current != null) return current;

        await _loading.WaitAsync();
        try
        {
            if (_papers != null) return _papers;

            var version = Volatile.Read(ref _version);
            var rows = await db.ArchivePapers.AsNoTracking()
                .Where(a => !a.IsDeleted)
                .Select(a => new { a.Id, a.Title, a.Abstract, a.ExtractedText, a.ProposalId })
                .ToListAsync();

            var built = rows.Select(a => new CachedPaper(
                a.Id,
                a.Title,
                a.ProposalId != null,
                a.ProposalId == null,
                TextMatch.Keywords(a.Title),
                TextMatch.ShingleHashes(a.Abstract ?? ""),
                TextMatch.ShingleHashes(a.ExtractedText))).ToList();

            // keep it only if the archive did not change while it was being built
            if (version == Volatile.Read(ref _version)) _papers = built;
            return built;
        }
        finally
        {
            _loading.Release();
        }
    }
}
