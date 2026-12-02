using Dapper;
using Yeetle.Application.Library;
using Yeetle.Domain.Clips;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Data;

// Pre-tagging's reads and writes (#127): New clips not looked at yet, and the automatic game tag.
public sealed class SqlitePreTagStore(SqliteConnectionFactory connections) : IPreTagStore
{
    public IReadOnlyList<PreTagCandidate> ClipsToPreTag()
    {
        using var connection = connections.Open();
        return connection.Query<(long Id, string RelativePath, string RecordedAt)>(
                """
                SELECT c.Id, c.RelativePath, c.RecordedAt FROM Clips c JOIN SourceFolders f ON f.Id = c.FolderId
                WHERE c.Decision = 'New' AND c.PreTagChecked = 0 AND f.Status <> 'Hidden'
                  AND NOT EXISTS (SELECT 1 FROM ClipTags t WHERE t.ClipId = c.Id);
                """)
            .Select(r => new PreTagCandidate(new ClipId(r.Id), r.RelativePath, DbTime.Read(r.RecordedAt)))
            .ToList();
    }

    public TagId? GameTag(string game)
    {
        using var connection = connections.Open();
        var id = connection.ExecuteScalar<long?>(
            """
            SELECT t.Id FROM Nodes t JOIN Nodes b ON b.Id = t.ParentId
            WHERE b.Kind = 'Box' AND b.ParentId IS NULL AND b.Name = @box AND b.Retired = 0
              AND t.Kind = 'Tag' AND t.Name = @game COLLATE NOCASE AND t.Retired = 0
            LIMIT 1;
            """,
            new { box = StarterTags.GameBox, game });
        return id is { } value ? new TagId(value) : null;
    }

    public void Done(ClipId clip, TagId? game)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        if (game is { } tag)
            connection.Execute("INSERT OR IGNORE INTO ClipTags (ClipId, TagId, Auto) VALUES (@clip, @tag, 1);",
                new { clip = clip.Value, tag = tag.Value }, transaction);
        connection.Execute("UPDATE Clips SET PreTagChecked = 1 WHERE Id = @clip;", new { clip = clip.Value }, transaction);
        transaction.Commit();
    }
}
