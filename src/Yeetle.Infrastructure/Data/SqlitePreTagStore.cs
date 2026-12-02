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

    // A game the user deleted stays deleted; one never there is added at the end of the Game box,
    // which is made (pick one) if the library has none.
    public TagId? GameTag(string game)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        var box = connection.ExecuteScalar<long?>(
            "SELECT Id FROM Nodes WHERE Kind = 'Box' AND ParentId IS NULL AND Name = @box AND Retired = 0 LIMIT 1;",
            new { box = StarterTags.GameBox }, transaction)
            ?? connection.ExecuteScalar<long>(
                """
                INSERT INTO Nodes (Kind, ParentId, Name, SortOrder, Rule)
                VALUES ('Box', NULL, @box, (SELECT COALESCE(MAX(SortOrder) + 1, 0) FROM Nodes WHERE ParentId IS NULL AND Kind = 'Box'), 'PickOne')
                RETURNING Id;
                """,
                new { box = StarterTags.GameBox }, transaction);
        var existing = connection.QueryFirstOrDefault<(long Id, bool Retired)?>(
            "SELECT Id, Retired FROM Nodes WHERE Kind = 'Tag' AND ParentId = @box AND Name = @game COLLATE NOCASE ORDER BY Retired LIMIT 1;",
            new { box, game }, transaction);
        long? id = existing switch
        {
            { Retired: false } live => live.Id,
            { Retired: true } => null,
            _ => connection.ExecuteScalar<long>(
                """
                INSERT INTO Nodes (Kind, ParentId, Name, SortOrder)
                VALUES ('Tag', @box, @game, (SELECT COALESCE(MAX(SortOrder) + 1, 0) FROM Nodes WHERE ParentId = @box AND Kind = 'Tag'))
                RETURNING Id;
                """,
                new { box, game }, transaction),
        };
        transaction.Commit();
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
