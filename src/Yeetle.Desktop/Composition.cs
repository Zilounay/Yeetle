using Microsoft.Extensions.DependencyInjection;
using Yeetle.App.Services;
using Yeetle.App.ViewModels;
using Yeetle.Application.Data;
using Yeetle.Application.Diagnostics;
using Yeetle.Application.Feedback;
using Yeetle.Application.Files;
using Yeetle.Application.Library;
using Yeetle.Application.Playback;
using Yeetle.Application.Sessions;
using Yeetle.Application.Settings;
using Yeetle.Application.Shell;
using Yeetle.Application.Statistics;
using Yeetle.Application.Tagging;
using Yeetle.Application.Updates;
using Yeetle.Infrastructure;
using Yeetle.Infrastructure.Clips;
using Yeetle.Infrastructure.Data;
using Yeetle.Infrastructure.Diagnostics;
using Yeetle.Infrastructure.Files;
using Yeetle.Infrastructure.Online;
using Yeetle.Infrastructure.Settings;
using Yeetle.Infrastructure.Shell;
using Yeetle.Infrastructure.Statistics;
using Yeetle.Infrastructure.Tagging;
using Yeetle.Infrastructure.Updates;
using Yeetle.Media.Vlc;

namespace Yeetle.Desktop;

// The only place that knows every implementation; everything else depends on interfaces.
internal static class Composition
{
    public static ServiceProvider CreateServices(LoadedSettings settings, AppPaths paths, IAppActivation activation) =>
        new ServiceCollection()
            .AddSingleton(settings)
            .AddSingleton(settings.Values)
            .AddSingleton(settings.Values.Backups)
            .AddSingleton(settings.Values.Library)
            .AddSingleton(settings.Values.Player)
            .AddSingleton(settings.Values.Review)
            .AddSingleton(settings.Values.General)
            .AddSingleton<ISettingsStore>(new JsonSettingsStore(paths.Settings))
            .AddSingleton<SettingsService>()
            .AddSingleton(paths)
            .AddSingleton(TimeProvider.System)
            .AddSingleton(activation)
            // Application
            .AddSingleton<ClipNavigator>()
            .AddSingleton<LibraryScanner>()
            .AddSingleton<ScanScheduler>()
            .AddSingleton<ClipDurations>()
            .AddSingleton<ClipLibrary>()
            .AddSingleton<SourceFolders>()
            .AddSingleton<SessionService>()
            .AddSingleton<FileOperations>()
            .AddSingleton<TagManager>()
            .AddSingleton<TagFileImport>()
            .AddSingleton<UpdateChecker>()
            .AddSingleton<RecordingFolderFinder>()
            .AddSingleton<GameActivity>()
            .AddSingleton<PreTagger>()
            .AddSingleton<UsageStatistics>()
            .AddSingleton<FeedbackSender>()
            .AddSingleton<HomeDashboard>()
            // Infrastructure
            .AddSingleton<FileLog>()
            .AddSingleton<ILog>(s => s.GetRequiredService<FileLog>())
            .AddSingleton<ILogFiles>(s => s.GetRequiredService<FileLog>())
            .AddSingleton<DiagnosticsText>()
            .AddSingleton<SqliteConnectionFactory>()
            .AddSingleton<IBackups, SqliteBackups>()
            .AddSingleton<IDatabaseStartup, SqliteDatabaseStartup>()
            .AddSingleton<IShell, WindowsShell>()
            .AddSingleton<ILibraryStore, SqliteLibraryStore>()
            .AddSingleton<IClipFiles, FileSystemClipFiles>()
            .AddSingleton<ObsLiveCheck>()
            .AddSingleton<ILiveCheck>(s => s.GetRequiredService<ObsLiveCheck>())
            .AddSingleton<IObsActivity>(s => s.GetRequiredService<ObsLiveCheck>())
            .AddSingleton<IFolderWatcher, FolderWatcher>()
            .AddSingleton<IStartWithWindows, StartWithWindows>()
            .AddSingleton<IObsHistory>(_ => new ObsLogHistory())
            .AddSingleton<IRunningApps, RunningApps>()
            .AddSingleton<IGameActivityStore, SqliteGameActivityStore>()
            .AddSingleton<IPreTagStore, SqlitePreTagStore>()
            .AddSingleton<IRecordingFolderSources, CaptureAppFolders>()
            .AddSingleton<ISessionStore, SqliteSessionStore>()
            .AddSingleton<IHomeStore, SqliteHomeStore>()
            .AddSingleton<SqliteTagStore>()
            .AddSingleton<IExplorerStore, SqliteExplorerStore>()
            .AddSingleton<ITagStore>(s => s.GetRequiredService<SqliteTagStore>())
            .AddSingleton<ITagEditor>(s => s.GetRequiredService<SqliteTagStore>())
            .AddSingleton<IVocabularyImportStore, SqliteVocabularyImportStore>()
            .AddSingleton<ITagFiles, JsonTagFiles>()
            .AddSingleton<IFileOperationStore, SqliteFileOperationStore>()
            .AddSingleton<IFileSystem, WindowsFileSystem>()
            .AddSingleton<IAppUpdates, VelopackUpdates>()
            .AddSingleton<IUsageStore, SqliteUsageStore>()
            .AddSingleton<ILibraryNumbers, SqliteLibraryNumbers>()
            .AddSingleton<IYeetleServer, YeetleServer>()
            // Media
            .AddSingleton<IClipPlayer, VlcClipPlayer>()
            .AddSingleton<IDurationReader, VlcDurationReader>()
            // App
            .AddSingleton<IFolderPicker, StorageFolderPicker>()
            .AddSingleton<IDialogs>(s => new WindowDialogs(s.GetRequiredService<SourceFoldersViewModel>,
                s.GetRequiredService<TagManagerViewModel>, s.GetRequiredService<SettingsViewModel>, s.GetRequiredService<IShell>()))
            .AddTransient<SetupViewModel>()
            .AddSingleton<Func<SetupViewModel>>(s => s.GetRequiredService<SetupViewModel>)
            .AddTransient<TagManagerViewModel>()
            .AddTransient<SettingsViewModel>()
            .AddTransient<HotkeysViewModel>()
            .AddTransient<StatisticsViewModel>()
            .AddTransient<ReportViewModel>()
            .AddTransient<ContactViewModel>()
            .AddSingleton<IClipboardText, WindowClipboard>()
            .AddSingleton<IAppRestart, DesktopRestart>()
            .AddTransient<SourceFoldersViewModel>()
            .AddSingleton<PlayerViewModel>()
            // One each for the session and the clip editor.
            .AddTransient<TagPanelViewModel>()
            .AddTransient<MarkersPanelViewModel>()
            .AddSingleton<LibraryLinks>()
            .AddSingleton<HomeViewModel>()
            .AddSingleton<ExplorerViewModel>()
            .AddSingleton<EditorViewModel>()
            .AddSingleton<SessionViewModel>()
            .AddSingleton<MainWindowViewModel>()
            .AddTransient<RecoveryViewModel>()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
}
