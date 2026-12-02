using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Yeetle.Application.Statistics;
using Yeetle.Infrastructure.Data;

namespace Yeetle.Infrastructure.Statistics;

// The statistics file (spec §10): its own SQLite file, so restoring a library backup does not roll it
// back and a problem with it never blocks the app.
public sealed class SqliteUsageStore(AppPaths paths) : IUsageStore
{
    private const string DayFormat = "yyyy-MM-dd";
    private const string SentThroughKey = "SentThrough";
    private const string SendFromKey = "SendFrom";

    private const string Schema =
        """
        CREATE TABLE IF NOT EXISTS Counters (
            Day   TEXT    NOT NULL,
            Name  TEXT    NOT NULL,
            Value INTEGER NOT NULL,
            PRIMARY KEY (Day, Name)
        );
        CREATE TABLE IF NOT EXISTS Sessions (
            Id            INTEGER PRIMARY KEY AUTOINCREMENT,
            EndedAt       TEXT    NOT NULL,
            ActiveSeconds INTEGER NOT NULL,
            Clips         INTEGER NOT NULL,
            Kept          INTEGER NOT NULL,
            Yeeted        INTEGER NOT NULL,
            Skipped       INTEGER NOT NULL,
            Tags          INTEGER NOT NULL,
            Markers       INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS State (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
        """;

    private bool _created;

    public void Add(DateTime day, IReadOnlyDictionary<string, long> counts)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var (name, value) in counts)
            connection.Execute(
                "INSERT INTO Counters (Day, Name, Value) VALUES (@day, @name, @value) ON CONFLICT (Day, Name) DO UPDATE SET Value = Value + @value;",
                new { day = Day(day), name, value }, transaction);
        transaction.Commit();
    }

    public void AddSession(SessionUsage session)
    {
        using var connection = Open();
        connection.Execute(
            """
            INSERT INTO Sessions (EndedAt, ActiveSeconds, Clips, Kept, Yeeted, Skipped, Tags, Markers)
            VALUES (@EndedAt, @ActiveSeconds, @Clips, @Kept, @Yeeted, @Skipped, @Tags, @Markers);
            """,
            new
            {
                EndedAt = DbTime.Write(session.EndedAt), session.ActiveSeconds, session.Clips, session.Kept, session.Yeeted,
                session.Skipped, session.Tags, session.Markers,
            });
    }

    public IReadOnlyDictionary<string, long> Totals()
    {
        using var connection = Open();
        return connection.Query<(string Name, long Value)>("SELECT Name, SUM(Value) FROM Counters GROUP BY Name;")
            .ToDictionary(c => c.Name, c => c.Value);
    }

    public IReadOnlyList<StoredSession> Sessions()
    {
        using var connection = Open();
        return SessionsSince(connection, string.Empty);
    }

    public (IReadOnlyList<UsageCounter> Counters, IReadOnlyList<StoredSession> Sessions) Unsent()
    {
        using var connection = Open();
        // Days are text that sorts in time order: the later of the two limits counts.
        var since = connection.ExecuteScalar<string?>("SELECT MAX(Value) FROM State WHERE Key IN (@SentThroughKey, @SendFromKey);",
            new { SentThroughKey, SendFromKey }) ?? string.Empty;
        var counters = connection.Query<(string Day, string Name, long Value)>(
                "SELECT Day, Name, Value FROM Counters WHERE Day >= @since ORDER BY Day, Name;", new { since })
            .Select(c => new UsageCounter(c.Day, c.Name, c.Value)).ToList();
        return (counters, SessionsSince(connection, since));
    }

    public void MarkSent(DateTime day) => Remember(SentThroughKey, day);

    public void NeverSendBefore(DateTime day) => Remember(SendFromKey, day);

    private void Remember(string key, DateTime day)
    {
        using var connection = Open();
        connection.Execute("INSERT INTO State (Key, Value) VALUES (@key, @value) ON CONFLICT (Key) DO UPDATE SET Value = @value;",
            new { key, value = Day(day) });
    }

    // Dates are text that sorts in time order, so "2026-12-03 21:…" comes after "2026-12-03".
    private static List<StoredSession> SessionsSince(SqliteConnection connection, string since) =>
        connection.Query<(long Id, string EndedAt, long ActiveSeconds, int Clips, int Kept, int Yeeted, int Skipped)>(
                "SELECT Id, EndedAt, ActiveSeconds, Clips, Kept, Yeeted, Skipped FROM Sessions WHERE EndedAt >= @since ORDER BY Id;",
                new { since })
            .Zip(connection.Query<(int Tags, int Markers)>("SELECT Tags, Markers FROM Sessions WHERE EndedAt >= @since ORDER BY Id;", new { since }))
            .Select(r => new StoredSession(r.First.Id, new SessionUsage(DbTime.Read(r.First.EndedAt), r.First.ActiveSeconds, r.First.Clips,
                r.First.Kept, r.First.Yeeted, r.First.Skipped, r.Second.Tags, r.Second.Markers)))
            .ToList();

    private SqliteConnection Open()
    {
        var connection = SqliteConnectionFactory.Open(paths.Statistics, SqliteOpenMode.ReadWriteCreate);
        if (!_created)
        {
            connection.Execute(Schema);
            _created = true;
        }
        return connection;
    }

    private static string Day(DateTime day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);
}
