using Dapper;
using Yeetle.Application.Library;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Data;

// The home dashboard's numbers (#96), in one connection. Clips of hidden folders are left out, as in
// the Explorer.
public sealed class SqliteHomeStore(SqliteConnectionFactory connections) : IHomeStore
{
    // The same clips a session plays (SqliteSessionStore): New, present, folder neither hidden nor offline.
    private const string PlayableNew = """
        FROM Clips c JOIN SourceFolders f ON f.Id = c.FolderId
        WHERE c.Decision = 'New' AND c.FileState = 'Present' AND f.Status <> 'Hidden' AND f.IsOffline = 0
        """;

    private const string Committed = "Committed";
    private const string Done = "Done";

    public HomeNumbers Read(DateTime reviewedSince, int recentlyKept)
    {
        using var connection = connections.Open();
        var ready = connection.QuerySingle<(int Clips, int Folders, string? Oldest, long DurationMs)>(
            "SELECT COUNT(*), COUNT(DISTINCT c.FolderId), MIN(c.RecordedAt), COALESCE(SUM(c.DurationMs), 0) " + PlayableNew + ";");

        var last = connection.QueryFirstOrDefault<(long Id, string EndedAt, int Kept, int Yeeted, int Skipped)?>(
            """
            SELECT s.Id, s.EndedAt, SUM(sc.Decision = 'Kept'), SUM(sc.Decision = 'Yeeted'), SUM(sc.Decision = 'New')
            FROM Sessions s JOIN SessionClips sc ON sc.SessionId = s.Id
            WHERE s.Outcome = @committed
            GROUP BY s.Id ORDER BY s.EndedAt DESC, s.Id DESC LIMIT 1;
            """, new { committed = Committed });
        LastSessionFigures? lastSession = null;
        if (last is { } session)
        {
            // Deletes and renames are asked for right after the commit, on that session's clips.
            var files = connection.QuerySingle<(int Deleted, int Renamed)>(
                """
                SELECT COALESCE(SUM(o.Kind = 'Delete'), 0), COALESCE(SUM(o.Kind = 'Rename'), 0)
                FROM FileOperations o
                WHERE o.Status = @done AND o.PlannedAt >= @endedAt
                  AND o.ClipId IN (SELECT ClipId FROM SessionClips WHERE SessionId = @id);
                """, new { done = Done, endedAt = session.EndedAt, id = session.Id });
            lastSession = new LastSessionFigures(session.Id, DbTime.Read(session.EndedAt), session.Kept, session.Yeeted, session.Skipped,
                files.Deleted, files.Renamed);
        }

        var kept = connection.Query<(long Id, string RelativePath, string RecordedAt)>(
                """
                SELECT c.Id, c.RelativePath, c.RecordedAt
                FROM Clips c JOIN SourceFolders f ON f.Id = c.FolderId
                JOIN SessionClips sc ON sc.ClipId = c.Id AND sc.Decision = 'Kept'
                WHERE c.Decision = 'Kept' AND f.Status <> 'Hidden'
                GROUP BY c.Id ORDER BY MAX(sc.ReviewedAt) DESC, c.Id DESC LIMIT @recentlyKept;
                """, new { recentlyKept })
            .Select(r => new KeptClip(new ClipId(r.Id), Path.GetFileName(r.RelativePath), DbTime.Read(r.RecordedAt)))
            .ToList();

        var reviewed = connection.Query<string>(
                "SELECT ReviewedAt FROM SessionClips WHERE Decision <> 'New' AND ReviewedAt >= @since;",
                new { since = DbTime.Write(reviewedSince) })
            .Select(DbTime.Read)
            .ToList();

        var perTag = connection.Query<(long TagId, int Clips)>(
                """
                SELECT t.TagId, COUNT(*)
                FROM ClipTags t JOIN Clips c ON c.Id = t.ClipId JOIN SourceFolders f ON f.Id = c.FolderId
                WHERE c.Decision = 'Kept' AND f.Status <> 'Hidden'
                GROUP BY t.TagId;
                """)
            .ToDictionary(r => new TagId(r.TagId), r => r.Clips);

        return new HomeNumbers(
            new ReadyFigures(ready.Clips, ready.Folders, ready.Oldest is { } oldest ? DbTime.Read(oldest) : null,
                TimeSpan.FromMilliseconds(ready.DurationMs)),
            lastSession, kept, reviewed, perTag);
    }
}
