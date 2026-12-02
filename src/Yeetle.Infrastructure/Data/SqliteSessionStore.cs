using System.Collections.Immutable;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Yeetle.Application.Sessions;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Sessions;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Data;

public sealed class SqliteSessionStore(SqliteConnectionFactory connections, TimeProvider clock) : ISessionStore
{
    private const string Committed = "Committed";
    private const string Discarded = "Discarded";

    // Clips a session can play: New, file present, folder neither hidden nor offline.
    private const string PlayableNew = """
        FROM Clips c JOIN SourceFolders f ON f.Id = c.FolderId
        WHERE c.Decision = 'New' AND c.FileState = 'Present' AND f.Status <> 'Hidden' AND f.IsOffline = 0
        """;

    private const string ClipColumns = "SELECT c.Id, f.Path AS FolderPath, c.RelativePath, c.RecordedAt ";

    // A clip's tags that can still be picked; retired ones are left on the clip (spec §6).
    private const string DeleteActiveTags =
        "DELETE FROM ClipTags WHERE ClipId = @id AND TagId IN (SELECT Id FROM Nodes WHERE Retired = 0);";

    public int CountNew()
    {
        using var connection = connections.Open();
        return connection.ExecuteScalar<int>("SELECT COUNT(*) " + PlayableNew + ";");
    }

    public IReadOnlyList<SessionClip> NewClips()
    {
        using var connection = connections.Open();
        var rows = connection.Query<ClipRow>(ClipColumns + PlayableNew + " ORDER BY c.SkippedAt IS NULL, c.RecordedAt, c.Id;");
        return WithTags(connection, rows.ToList());
    }

    public IReadOnlyList<SessionClip> Clips(IReadOnlyCollection<ClipId> ids)
    {
        using var connection = connections.Open();
        var rows = connection.Query<ClipRow>(
            ClipColumns + "FROM Clips c JOIN SourceFolders f ON f.Id = c.FolderId WHERE c.Id IN @ids;",
            new { ids = ids.Select(i => i.Value).ToList() });
        return WithTags(connection, rows.ToList());
    }

    public long Start(DateTime now)
    {
        using var connection = connections.Open();
        return connection.ExecuteScalar<long>("INSERT INTO Sessions (StartedAt) VALUES (@now) RETURNING Id;",
            new { now = DbTime.Write(now) });
    }

    // Only the latest entry matters for recovery, so older ones are dropped as new ones arrive.
    public void Journal(long sessionId, SessionSnapshot snapshot, DateTime now)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        var seq = connection.ExecuteScalar<long>(
            "INSERT INTO SessionJournal (SessionId, Snapshot, CreatedAt) VALUES (@sessionId, @json, @now) RETURNING Seq;",
            new { sessionId, json = SnapshotJson.Write(snapshot), now = DbTime.Write(now) }, transaction);
        connection.Execute("DELETE FROM SessionJournal WHERE SessionId = @sessionId AND Seq < @seq;",
            new { sessionId, seq }, transaction);
        transaction.Commit();
    }

    public UnfinishedSession? FindUnfinished()
    {
        using var connection = connections.Open();
        var row = connection.QueryFirstOrDefault<(long Id, string StartedAt, string? Snapshot)>(
            """
            SELECT s.Id, s.StartedAt,
                   (SELECT j.Snapshot FROM SessionJournal j WHERE j.SessionId = s.Id ORDER BY j.Seq DESC LIMIT 1)
            FROM Sessions s WHERE s.Outcome IS NULL ORDER BY s.Id DESC LIMIT 1;
            """);
        if (row.Id == 0)
            return null;
        // A session that crashed before its first entry has nothing to recover.
        if (row.Snapshot is null)
        {
            Close(connection, row.Id, Discarded, clock.GetLocalNow().DateTime);
            return null;
        }
        return new UnfinishedSession(row.Id, DbTime.Read(row.StartedAt), SnapshotJson.Read(row.Snapshot));
    }

    public void Commit(long sessionId, IReadOnlyList<ClipReview> clips, DateTime now)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        var handled = clips.Select((clip, position) => (clip, position)).Where(c => c.clip.Visited || c.clip.Decision != Decision.New);
        foreach (var (clip, position) in handled)
        {
            // The sessions history (#72): what was decided then, and the tags then.
            connection.Execute(
                """
                INSERT INTO SessionClips (SessionId, ClipId, Position, Decision, ReviewedAt)
                VALUES (@sessionId, @clipId, @position, @decision, @reviewedAt);
                """,
                new
                {
                    sessionId, clipId = clip.Clip.Value, position, decision = clip.Decision.ToString(),
                    // The clip on screen when the session ended was seen, not left: it counts from then.
                    reviewedAt = DbTime.Write(clip.ReviewedAt ?? now),
                }, transaction);
            connection.Execute(
                """
                INSERT INTO SessionClipTags (SessionId, ClipId, TagId)
                SELECT @sessionId, @clipId, Id FROM Nodes WHERE Id = @tagId AND Kind = 'Tag' AND Retired = 0;
                """,
                clip.Tags.Select(t => new { sessionId, clipId = clip.Clip.Value, tagId = t.Value }), transaction);
            connection.Execute(
                """
                UPDATE Clips SET Decision = @decision,
                    SkippedAt = CASE WHEN @decision = 'New' THEN @now ELSE NULL END
                WHERE Id = @id;
                """,
                new { id = clip.Clip.Value, decision = clip.Decision.ToString(), now = DbTime.Write(now) }, transaction);
            // Retired tags already on the clip stay; one retired after the snapshot was taken is skipped.
            connection.Execute(DeleteActiveTags, new { id = clip.Clip.Value }, transaction);
            // A decided clip confirms its pre-applied tags; a skipped one, still New, keeps them marked (#127).
            connection.Execute(
                """
                INSERT INTO ClipTags (ClipId, TagId, Auto)
                SELECT @clipId, Id, @auto FROM Nodes WHERE Id = @tagId AND Kind = 'Tag' AND Retired = 0;
                """,
                clip.Tags.Select(t => new
                {
                    clipId = clip.Clip.Value, tagId = t.Value,
                    auto = clip.Decision == Decision.New && clip.Auto.Contains(t),
                }), transaction);
            connection.Execute("DELETE FROM Markers WHERE ClipId = @id;", new { id = clip.Clip.Value }, transaction);
            connection.Execute("INSERT INTO Markers (ClipId, PositionMs, Label) VALUES (@clipId, @positionMs, @label);",
                clip.Markers.Select(m => new
                {
                    clipId = clip.Clip.Value, positionMs = (long)m.Position.TotalMilliseconds, label = m.Label,
                }), transaction);
        }
        Close(connection, sessionId, Committed, now, transaction);
        transaction.Commit();
    }

    // Committed sessions that recorded their clips, most recent first (#72).
    public IReadOnlyList<PastSession> History()
    {
        using var connection = connections.Open();
        var sessions = connection.Query<(long Id, string StartedAt, string EndedAt)>(
            """
            SELECT s.Id, s.StartedAt, s.EndedAt FROM Sessions s
            WHERE s.Outcome = 'Committed' AND EXISTS (SELECT 1 FROM SessionClips sc WHERE sc.SessionId = s.Id)
            ORDER BY s.StartedAt DESC, s.Id DESC;
            """).ToList();
        var clips = connection.Query<(long SessionId, long ClipId, int Position, string Decision, string? ReviewedAt)>(
                "SELECT SessionId, ClipId, Position, Decision, ReviewedAt FROM SessionClips ORDER BY SessionId, Position;")
            .ToLookup(c => c.SessionId);
        var tags = connection.Query<(long SessionId, long ClipId, long TagId)>("SELECT SessionId, ClipId, TagId FROM SessionClipTags;")
            .ToLookup(t => (t.SessionId, t.ClipId), t => new TagId(t.TagId));
        return sessions.Select(s => new PastSession(s.Id, DbTime.Read(s.StartedAt), DbTime.Read(s.EndedAt),
            clips[s.Id].Select(c => new PastReview(new ClipId(c.ClipId), c.Position, Enum.Parse<Decision>(c.Decision),
                c.ReviewedAt is { } at ? DbTime.Read(at) : null, tags[(s.Id, c.ClipId)].ToImmutableHashSet())).ToList())).ToList();
    }

    public void Discard(long sessionId, DateTime now)
    {
        using var connection = connections.Open();
        Close(connection, sessionId, Discarded, now);
    }

    private static void Close(SqliteConnection connection, long sessionId, string outcome, DateTime now,
        SqliteTransaction? transaction = null)
    {
        connection.Execute("UPDATE Sessions SET Outcome = @outcome, EndedAt = @now WHERE Id = @sessionId;",
            new { sessionId, outcome, now = DbTime.Write(now) }, transaction);
        connection.Execute("DELETE FROM SessionJournal WHERE SessionId = @sessionId;", new { sessionId }, transaction);
    }

    private static List<SessionClip> WithTags(SqliteConnection connection, List<ClipRow> rows)
    {
        // Retired tags cannot be picked, so a session leaves them out (and its commit leaves them be).
        var tags = connection.Query<(long ClipId, long TagId, bool Auto)>(
                """
                SELECT ct.ClipId, ct.TagId, ct.Auto FROM ClipTags ct JOIN Nodes n ON n.Id = ct.TagId
                WHERE ct.ClipId IN @ids AND n.Retired = 0;
                """, new { ids = rows.Select(r => r.Id).ToList() })
            .ToLookup(t => t.ClipId);
        // Markers get numbers 1, 2, 3... in position order, as stored rows have none.
        var markers = connection.Query<(long ClipId, long PositionMs, string Label)>(
                "SELECT ClipId, PositionMs, Label FROM Markers WHERE ClipId IN @ids ORDER BY PositionMs, Id;",
                new { ids = rows.Select(r => r.Id).ToList() })
            .ToLookup(m => m.ClipId);
        return rows.Select(r => new SessionClip(new ClipId(r.Id), Path.Combine(r.FolderPath, r.RelativePath),
            DbTime.Read(r.RecordedAt), tags[r.Id].Select(t => new TagId(t.TagId)).ToImmutableHashSet())
        {
            Auto = tags[r.Id].Where(t => t.Auto).Select(t => new TagId(t.TagId)).ToImmutableHashSet(),
            Markers = markers[r.Id].Select((m, i) => new Marker(i + 1, TimeSpan.FromMilliseconds(m.PositionMs), m.Label))
                .ToImmutableList(),
        }).ToList();
    }

    private sealed class ClipRow
    {
        public long Id { get; init; }
        public string FolderPath { get; init; } = string.Empty;
        public string RelativePath { get; init; } = string.Empty;
        public string RecordedAt { get; init; } = string.Empty;
    }

    // The snapshot as compact JSON, independent of how the domain types are shaped.
    private static class SnapshotJson
    {
        public static string Write(SessionSnapshot snapshot) => JsonSerializer.Serialize(new SnapshotDto(
            snapshot.Position,
            snapshot.Clips.Select(c => new ClipDto(c.Clip.Value, c.Decision.ToString(),
                c.Tags.Select(t => t.Value).ToList(), c.CarriedOver.Select(t => t.Value).ToList(), c.Visited,
                c.Markers.Select(m => new MarkerDto(m.Number, (long)m.Position.TotalMilliseconds, m.Label)).ToList(),
                c.ReviewedAt is { } at ? DbTime.Write(at) : null,
                c.Auto.Select(t => t.Value).ToList())).ToList()));

        public static SessionSnapshot Read(string json)
        {
            var dto = JsonSerializer.Deserialize<SnapshotDto>(json)!;
            return new SessionSnapshot(dto.Position, dto.Clips.Select(c => new ClipReview(
                new ClipId(c.Id), Enum.Parse<Decision>(c.Decision),
                c.Tags.Select(t => new TagId(t)).ToImmutableHashSet(),
                c.CarriedOver.Select(t => new TagId(t)).ToImmutableHashSet(),
                c.Visited)
            {
                // Journals written before markers existed have none.
                Markers = (c.Markers ?? []).Select(m => new Marker(m.Number, TimeSpan.FromMilliseconds(m.PositionMs), m.Label))
                    .ToImmutableList(),
                // Journals written before decision times were kept have none (#72).
                ReviewedAt = c.ReviewedAt is { } at ? DbTime.Read(at) : null,
                // Journals written before pre-tagging have none (#127).
                Auto = (c.Auto ?? []).Select(t => new TagId(t)).ToImmutableHashSet(),
            }).ToList());
        }

        private sealed record SnapshotDto(int Position, List<ClipDto> Clips);

        private sealed record ClipDto(
            long Id, string Decision, List<long> Tags, List<long> CarriedOver, bool Visited, List<MarkerDto>? Markers,
            string? ReviewedAt = null, List<long>? Auto = null);

        private sealed record MarkerDto(int Number, long PositionMs, string Label);
    }
}
