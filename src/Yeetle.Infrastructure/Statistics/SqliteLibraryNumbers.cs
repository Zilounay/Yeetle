using Dapper;
using Yeetle.Application.Statistics;
using Yeetle.Domain.Tagging;
using Yeetle.Infrastructure.Data;

namespace Yeetle.Infrastructure.Statistics;

// The library's numbers for the user's dashboard (#21); only reads.
public sealed class SqliteLibraryNumbers(SqliteConnectionFactory connections) : ILibraryNumbers
{
    private const int TopCount = 5;

    public LibraryNumbers Read()
    {
        using var connection = connections.Open();
        var clips = connection.QuerySingle<(int Clips, int New, int Kept, int Yeeted, long DurationMs)>(
            """
            SELECT COUNT(*), COALESCE(SUM(Decision = 'New'), 0), COALESCE(SUM(Decision = 'Kept'), 0),
                   COALESCE(SUM(Decision = 'Yeeted'), 0), COALESCE(SUM(DurationMs), 0)
            FROM Clips;
            """);
        var sessions = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM Sessions WHERE Outcome = 'Committed';");
        var largest = connection.ExecuteScalar<int>("SELECT COALESCE(MAX(n), 0) FROM (SELECT COUNT(*) AS n FROM SessionClips GROUP BY SessionId);");
        var markers = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM Markers;");
        return new LibraryNumbers(clips.Clips, clips.New, clips.Kept, clips.Yeeted, clips.DurationMs, sessions, largest, markers,
            Top(games: true), Top(games: false));

        // The tags of the top Game box are the games; every other tag is a tag.
        List<(string Name, int Clips)> Top(bool games) => connection.Query<(string, int)>(
            """
            SELECT t.Name, COUNT(*) FROM ClipTags ct
            JOIN Nodes t ON t.Id = ct.TagId
            JOIN Nodes b ON b.Id = t.ParentId
            WHERE (b.ParentId IS NULL AND b.Name = @game) = @games
            GROUP BY t.Id ORDER BY COUNT(*) DESC, t.Name LIMIT @top;
            """, new { games, game = StarterTags.GameBox, top = TopCount }).ToList();
    }
}
