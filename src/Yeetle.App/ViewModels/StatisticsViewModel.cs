using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.Application.Settings;
using Yeetle.Application.Shell;
using Yeetle.Application.Statistics;

namespace Yeetle.App.ViewModels;

public sealed record StatRow(string Label, string Value);

public sealed record StatGroup(string Title, IReadOnlyList<StatRow> Rows);

// Settings › Your stats (#21): a plain list of the user's own numbers, and the switch that shares the
// counts.
public sealed partial class StatisticsViewModel(
    UsageStatistics statistics, IUsageStore store, ILibraryNumbers library, SettingsService settings, IShell shell) : ViewModelBase
{
    // The privacy notice on GitHub (#30): exactly what is sent.
    [RelayCommand]
    private void OpenPrivacy() => shell.OpenLink(YeetleLinks.Privacy);

    private const int SecondsPerMinute = 60;
    private const int MinutesPerHour = 60;
    private const int MillisecondsPerSecond = 1000;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    private IReadOnlyList<StatGroup>? _groups;

    // Placeholders show until the first numbers arrive (invariant 7).
    public bool IsLoading => Groups is null;

    public bool Send
    {
        get => settings.Values.Statistics.Send;
        set
        {
            if (value == Send)
                return;
            _ = SetSendAsync(value);
        }
    }

    private async Task SetSendAsync(bool send)
    {
        await statistics.SetSendingAsync(send);
        OnPropertyChanged(nameof(Send));
    }

    public async Task LoadAsync()
    {
        await statistics.FlushAsync();
        var (totals, sessions, numbers) = await Task.Run(() => (store.Totals(), store.Sessions(), library.Read()));
        long Total(string name) => totals.GetValueOrDefault(name);
        var groups = new List<StatGroup>
        {
            new(Strings.StatsTimeTitle,
            [
                new(Strings.StatsTimeSession, Duration(Total(UsageNames.SecondsSession))),
                new(Strings.StatsTimeFocus, Duration(Total(UsageNames.SecondsFocus))),
                new(Strings.StatsTimeOpen, Duration(Total(UsageNames.SecondsOpen))),
                new(Strings.StatsTimeTray, Duration(Total(UsageNames.SecondsTray))),
                new(Strings.StatsStarts, Number(Total(UsageNames.AppStarts))),
            ]),
            new(Strings.StatsClipsTitle,
            [
                new(Strings.StatsClipsTotal, Number(numbers.Clips)),
                new(Strings.StatsClipsKept, Number(numbers.Kept)),
                new(Strings.StatsClipsYeeted, Number(numbers.Yeeted)),
                new(Strings.StatsClipsNew, Number(numbers.New)),
                new(Strings.StatsClipsLength, Duration(numbers.DurationMs / MillisecondsPerSecond)),
                new(Strings.StatsMarkers, Number(numbers.Markers)),
            ]),
            new(Strings.StatsSessionsTitle,
            [
                new(Strings.StatsSessionsCount, Number(numbers.Sessions)),
                new(Strings.StatsSessionsLargest, string.Format(Strings.StatsClipsFormat, numbers.LargestSession)),
                new(Strings.StatsSessionsAverage, sessions.Count == 0 ? Strings.StatsNotReady : $"{sessions.Average(s => s.Usage.Clips):0.#}"),
                new(Strings.StatsSessionsLength, sessions.Count == 0 ? Strings.StatsNotReady : Duration((long)sessions.Average(s => s.Usage.ActiveSeconds))),
                new(Strings.StatsSessionsLongest, sessions.Count == 0 ? Strings.StatsNotReady : Duration(sessions.Max(s => s.Usage.ActiveSeconds))),
            ]),
        };
        if (numbers.TopGames.Count > 0)
            groups.Add(new StatGroup(Strings.StatsGamesTitle, Top(numbers.TopGames)));
        if (numbers.TopTags.Count > 0)
            groups.Add(new StatGroup(Strings.StatsTagsTitle, Top(numbers.TopTags)));
        Groups = groups;
    }

    private static List<StatRow> Top(IReadOnlyList<(string Name, int Clips)> top) =>
        top.Select(t => new StatRow(t.Name, string.Format(Strings.StatsClipsFormat, t.Clips))).ToList();

    private static string Number(long value) => value.ToString("N0");

    private static string Duration(long seconds)
    {
        var minutes = seconds / SecondsPerMinute;
        return minutes < MinutesPerHour
            ? string.Format(Strings.StatsMinutesFormat, minutes)
            : string.Format(Strings.StatsHoursFormat, minutes / MinutesPerHour, minutes % MinutesPerHour);
    }
}
