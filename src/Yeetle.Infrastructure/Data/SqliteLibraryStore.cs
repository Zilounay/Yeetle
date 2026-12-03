using Dapper;
using Yeetle.Application.Library;
using Yeetle.Domain.Clips;

namespace Yeetle.Infrastructure.Data;

public sealed class SqliteLibraryStore(SqliteConnectionFactory connections) : ILibraryStore
{
    public IReadOnlyList<SourceFolder> Folders()
    {
        using var connection = connections.Open();
        return connection.Query<FolderRow>(
                "SELECT Id, Path, IncludeSubfolders, Status, IsOffline, FirstScanDone FROM SourceFolders ORDER BY Path;")
            .Select(r => r.ToFolder())
            .ToList();
    }

    public SourceFolder AddFolder(string path, bool includeSubfolders, DateTime now)
    {
        using var connection = connections.Open();
        var id = connection.ExecuteScalar<long>(
            """
            INSERT INTO SourceFolders (Path, IncludeSubfolders, AddedAt) VALUES (@path, @includeSubfolders, @now)
            RETURNING Id;
            """,
            new { path, includeSubfolders, now = DbTime.Write(now) });
        return new SourceFolder(id, path, includeSubfolders, FolderStatus.Active, IsOffline: false, FirstScanDone: false);
    }

    public void SetIncludeSubfolders(long folderId, bool include)
    {
        using var connection = connections.Open();
        connection.Execute("UPDATE SourceFolders SET IncludeSubfolders = @include WHERE Id = @folderId;", new { folderId, include });
    }

    public void SetFolderStatus(long folderId, FolderStatus status)
    {
        using var connection = connections.Open();
        connection.Execute("UPDATE SourceFolders SET Status = @status WHERE Id = @folderId;", new { folderId, status = status.ToString() });
    }

    public void SetFolderOffline(long folderId, bool offline)
    {
        using var connection = connections.Open();
        connection.Execute("UPDATE SourceFolders SET IsOffline = @offline WHERE Id = @folderId;", new { folderId, offline });
    }

    public void SetFirstScanDone(long folderId)
    {
        using var connection = connections.Open();
        connection.Execute("UPDATE SourceFolders SET FirstScanDone = 1 WHERE Id = @folderId;", new { folderId });
    }

    public void DeleteFolder(long id)
    {
        using var connection = connections.Open();
        connection.Execute("DELETE FROM SourceFolders WHERE Id = @id;", new { id });
    }

    public int CountClips(long folderId)
    {
        using var connection = connections.Open();
        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM Clips WHERE FolderId = @folderId;", new { folderId });
    }

    public IReadOnlyList<KnownClip> ClipsIn(long folderId)
    {
        using var connection = connections.Open();
        return connection.Query<ClipRow>(
                "SELECT Id, RelativePath, SizeBytes, ModifiedAt, FileState FROM Clips WHERE FolderId = @folderId;",
                new { folderId })
            .Select(r => new KnownClip(new ClipId(r.Id), r.RelativePath, r.SizeBytes, DbTime.Read(r.ModifiedAt),
                Enum.Parse<FileState>(r.FileState)))
            .ToList();
    }

    public void Apply(long folderId, ScanChanges changes, DateTime now)
    {
        using var connection = connections.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute(
            """
            INSERT INTO Clips (FolderId, RelativePath, OriginalFileName, SizeBytes, ModifiedAt, RecordedAt, Decision, AddedAt)
            VALUES (@folderId, @RelativePath, @OriginalFileName, @SizeBytes, @ModifiedAt, @RecordedAt, @Decision, @now);
            """,
            changes.Added.Select(c => new
            {
                folderId,
                c.File.RelativePath,
                OriginalFileName = Path.GetFileName(c.File.RelativePath),
                c.File.SizeBytes,
                ModifiedAt = DbTime.Write(c.File.ModifiedAt),
                RecordedAt = DbTime.Write(c.RecordedAt),
                Decision = c.Decision.ToString(),
                now = DbTime.Write(now),
            }),
            transaction);
        connection.Execute(
            // A changed file may play for another length: it is read again.
            "UPDATE Clips SET SizeBytes = @SizeBytes, ModifiedAt = @ModifiedAt, DurationMs = NULL WHERE Id = @Id;",
            changes.Refreshed.Select(r => new { Id = r.Id.Value, r.File.SizeBytes, ModifiedAt = DbTime.Write(r.File.ModifiedAt) }),
            transaction);
        SetFileState(changes.Missing, FileState.Missing);
        SetFileState(changes.Found, FileState.Present);
        // A file that could not be read while it was missing gets another try.
        connection.Execute("UPDATE Clips SET DurationMs = NULL WHERE Id = @Id AND DurationMs = @unreadable;",
            changes.Found.Select(c => new { Id = c.Value, unreadable = ClipDurations.Unreadable }), transaction);
        transaction.Commit();

        void SetFileState(IEnumerable<ClipId> clips, FileState state) => connection.Execute(
            "UPDATE Clips SET FileState = @state WHERE Id = @Id;",
            clips.Select(c => new { Id = c.Value, state = state.ToString() }),
            transaction);
    }

    public IReadOnlyList<ClipFile> ClipsWithoutDuration(int limit)
    {
        using var connection = connections.Open();
        return connection.Query<(long Id, string FolderPath, string RelativePath)>(
                """
                SELECT c.Id, f.Path, c.RelativePath
                FROM Clips c JOIN SourceFolders f ON f.Id = c.FolderId
                WHERE c.DurationMs IS NULL AND c.FileState = 'Present' AND f.IsOffline = 0 AND f.Status <> 'Hidden'
                ORDER BY c.Id LIMIT @limit;
                """, new { limit })
            .Select(r => new ClipFile(new ClipId(r.Id), Path.Combine(r.FolderPath, r.RelativePath)))
            .ToList();
    }

    public void SetDuration(ClipId clip, long durationMs)
    {
        using var connection = connections.Open();
        connection.Execute("UPDATE Clips SET DurationMs = @durationMs WHERE Id = @id;", new { id = clip.Value, durationMs });
    }

    private sealed class FolderRow
    {
        public long Id { get; init; }
        public string Path { get; init; } = string.Empty;
        public bool IncludeSubfolders { get; init; }
        public string Status { get; init; } = string.Empty;
        public bool IsOffline { get; init; }
        public bool FirstScanDone { get; init; }

        public SourceFolder ToFolder() =>
            new(Id, Path, IncludeSubfolders, Enum.Parse<FolderStatus>(Status), IsOffline, FirstScanDone);
    }

    private sealed class ClipRow
    {
        public long Id { get; init; }
        public string RelativePath { get; init; } = string.Empty;
        public long SizeBytes { get; init; }
        public string ModifiedAt { get; init; } = string.Empty;
        public string FileState { get; init; } = string.Empty;
    }
}
