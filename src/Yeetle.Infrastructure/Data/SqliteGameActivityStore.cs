using Dapper;
using Yeetle.Application.Library;

namespace Yeetle.Infrastructure.Data;

// When each known game ran (#127). Times are stored like every other date (DbTime), which sorts as text.
public sealed class SqliteGameActivityStore(SqliteConnectionFactory connections) : IGameActivityStore
{
    public void Seen(IReadOnlySet<string> games, DateTime now, TimeSpan gap)
    {
        if (games.Count == 0)
            return;
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        foreach (var game in games)
        {
            var extended = connection.Execute(
                """
                UPDATE GameActivity SET LastSeenAt = @now
                WHERE Id = (SELECT Id FROM GameActivity WHERE Game = @game AND LastSeenAt >= @since ORDER BY LastSeenAt DESC LIMIT 1);
                """,
                new { game, now = DbTime.Write(now), since = DbTime.Write(now - gap) }, transaction);
            if (extended == 0)
                connection.Execute("INSERT INTO GameActivity (Game, StartedAt, LastSeenAt) VALUES (@game, @now, @now);",
                    new { game, now = DbTime.Write(now) }, transaction);
        }
        transaction.Commit();
    }

    public IReadOnlySet<string> At(DateTime time, TimeSpan slack)
    {
        using var connection = connections.Open();
        return connection.Query<string>(
                "SELECT DISTINCT Game FROM GameActivity WHERE StartedAt <= @late AND LastSeenAt >= @early;",
                new { late = DbTime.Write(time + slack), early = DbTime.Write(time - slack) })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public void ForgetBefore(DateTime time)
    {
        using var connection = connections.Open();
        connection.Execute("DELETE FROM GameActivity WHERE LastSeenAt < @time;", new { time = DbTime.Write(time) });
    }
}
