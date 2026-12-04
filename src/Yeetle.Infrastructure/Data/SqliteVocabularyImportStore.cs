using Dapper;
using Yeetle.Application.Tagging;
using Yeetle.Domain.Tagging;

namespace Yeetle.Infrastructure.Data;

// Adds a tags file to the Nodes tree (spec §6), remembering every path it brings in ImportedPaths.
public sealed class SqliteVocabularyImportStore(SqliteConnectionFactory connections) : IVocabularyImportStore
{
    public LibraryGames Games(string gameBox)
    {
        using var connection = connections.Open();
        var isEmpty = !connection.ExecuteScalar<bool>("SELECT EXISTS (SELECT 1 FROM Nodes);");
        var names = connection.Query<string>(
            """
            SELECT tag.Name FROM Nodes tag
            JOIN Nodes box ON box.Id = tag.ParentId
            WHERE box.ParentId IS NULL AND box.Kind = @box AND box.Name = @gameBox COLLATE NOCASE
              AND tag.Kind = @tag AND tag.Retired = 0 AND box.Retired = 0;
            """,
            new { gameBox, box = NodeKind.Box.ToString(), tag = NodeKind.Tag.ToString() }).ToList();
        return new LibraryGames(isEmpty, names);
    }

    public IReadOnlySet<string> RetiredPaths(IReadOnlyCollection<string> paths)
    {
        using var connection = connections.Open();
        return connection.Query<string>(
            "SELECT p.Path FROM ImportedPaths p JOIN Nodes n ON n.Id = p.NodeId WHERE n.Retired = 1 AND p.Path IN @paths;",
            new { paths }).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public void Revive(IReadOnlyCollection<string> paths)
    {
        using var connection = connections.Open();
        connection.Execute(
            "UPDATE Nodes SET Retired = 0 WHERE Retired = 1 AND Id IN (SELECT NodeId FROM ImportedPaths WHERE Path IN @paths);",
            new { paths });
    }

    public int AddMissing(VocabularyTemplate template)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        var nodes = connection.Query<NodeRow>("SELECT Id, Kind, ParentId, Name, Retired FROM Nodes;", transaction: transaction)
            .Select(n => new VocabularyNode(n.Id, Enum.Parse<NodeKind>(n.Kind), n.ParentId, n.Name, n.Retired))
            .ToList();
        var paths = connection.Query<(string Path, long NodeId)>("SELECT Path, NodeId FROM ImportedPaths;", transaction: transaction)
            .ToDictionary(p => p.Path, p => p.NodeId);
        var plan = VocabularyMerge.Plan(template, nodes, paths);
        if (plan.IsEmpty)
            return 0;

        var created = new List<long>(plan.NewNodes.Count);
        foreach (var node in plan.NewNodes)
        {
            var parentId = node.Parent.PlannedIndex is { } index ? created[index] : node.Parent.ExistingId;
            var isBox = node.Kind == NodeKind.Box;
            // Last among its siblings, as a node added in the Tag Manager.
            created.Add(connection.ExecuteScalar<long>(
                """
                INSERT INTO Nodes (Kind, ParentId, Name, SortOrder, Rule, Required)
                VALUES (@kind, @parentId, @name,
                        (SELECT COALESCE(MAX(SortOrder) + 1, 0) FROM Nodes WHERE ParentId IS @parentId AND Kind = @kind),
                        @rule, @required)
                RETURNING Id;
                """,
                new
                {
                    kind = node.Kind.ToString(),
                    parentId,
                    name = node.Name,
                    rule = isBox ? node.Rule.ToString() : null,
                    required = isBox && node.Required,
                },
                transaction));
        }
        var remembered = plan.NewNodes.Select((n, i) => new { path = n.Path, nodeId = created[i] })
            .Concat(plan.MatchedPaths.Select(m => new { path = m.Key, nodeId = m.Value }));
        connection.Execute("INSERT OR REPLACE INTO ImportedPaths (Path, NodeId) VALUES (@path, @nodeId);", remembered, transaction);
        transaction.Commit();
        return plan.NewTagCount;
    }

    // Nodes found again get the file's name, place and rules and come back if deleted; new ones are
    // created; the rest are retired with their hotkeys freed, as a delete does (spec §6).
    public (int Added, int Retired) Reset(VocabularyTemplate template)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        var nodes = connection.Query<NodeRow>("SELECT Id, Kind, ParentId, Name, Retired FROM Nodes;", transaction: transaction)
            .Select(n => new VocabularyNode(n.Id, Enum.Parse<NodeKind>(n.Kind), n.ParentId, n.Name, n.Retired))
            .ToList();
        var paths = connection.Query<(string Path, long NodeId)>("SELECT Path, NodeId FROM ImportedPaths;", transaction: transaction)
            .ToDictionary(p => p.Path, p => p.NodeId);
        var plan = VocabularyReset.Plan(template, nodes, paths);

        var ids = new List<long>(plan.Nodes.Count);
        foreach (var node in plan.Nodes)
        {
            var isBox = node.Kind == NodeKind.Box;
            var values = new
            {
                id = node.ExistingId,
                kind = node.Kind.ToString(),
                parentId = node.Parent is { } parent ? ids[parent] : (long?)null,
                name = node.Name,
                order = node.Order,
                rule = isBox ? node.Rule.ToString() : null,
                required = isBox && node.Required,
            };
            if (node.ExistingId is { } existing)
            {
                connection.Execute(
                    """
                    UPDATE Nodes SET ParentId = @parentId, Name = @name, SortOrder = @order, Rule = @rule,
                                     Required = @required, Retired = 0
                    WHERE Id = @id;
                    """, values, transaction);
                ids.Add(existing);
            }
            else
            {
                ids.Add(connection.ExecuteScalar<long>(
                    """
                    INSERT INTO Nodes (Kind, ParentId, Name, SortOrder, Rule, Required)
                    VALUES (@kind, @parentId, @name, @order, @rule, @required)
                    RETURNING Id;
                    """, values, transaction));
            }
        }
        connection.Execute("UPDATE Nodes SET Retired = 1, Hotkey = NULL WHERE Id = @id;",
            plan.Retire.Select(id => new { id }), transaction);
        connection.Execute("INSERT OR REPLACE INTO ImportedPaths (Path, NodeId) VALUES (@path, @nodeId);",
            plan.Nodes.Select((n, i) => new { path = n.Path, nodeId = ids[i] }), transaction);
        transaction.Commit();
        return (plan.NewTagCount, plan.RetiredCount);
    }

    private sealed class NodeRow
    {
        public long Id { get; init; }
        public string Kind { get; init; } = string.Empty;
        public long? ParentId { get; init; }
        public string Name { get; init; } = string.Empty;
        public bool Retired { get; init; }
    }
}
