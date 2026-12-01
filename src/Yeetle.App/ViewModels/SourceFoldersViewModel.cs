using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Yeetle.App.Resources;
using Yeetle.App.Services;
using Yeetle.Application.Library;

namespace Yeetle.App.ViewModels;

// One row: the path, Include subfolders and Remove folder (#135).
public sealed partial class SourceFolderItemViewModel(SourceFolder folder, SourceFoldersViewModel owner) : ViewModelBase
{
    [ObservableProperty]
    private bool _includeSubfolders = folder.IncludeSubfolders;

    public SourceFolder Folder { get; } = folder;

    public string Path => Folder.Path;

    partial void OnIncludeSubfoldersChanged(bool value) => _ = owner.SetIncludeSubfoldersAsync(this, value);

    [RelayCommand]
    private Task RemoveAsync() => owner.RemoveAsync(this);
}

// The Source folders window of Settings > Library (spec §4, §11). Rescan stays in Settings.
public sealed partial class SourceFoldersViewModel(
    SourceFolders folders, ScanScheduler scans, IFolderPicker picker) : ViewModelBase
{
    [ObservableProperty]
    private string _problem = string.Empty;

    [ObservableProperty]
    private bool _isEmpty;

    public ObservableCollection<SourceFolderItemViewModel> Folders { get; } = [];

    public async Task LoadAsync()
    {
        var list = await folders.ListAsync();
        Folders.Clear();
        foreach (var folder in list)
            Folders.Add(new SourceFolderItemViewModel(folder, this));
        IsEmpty = Folders.Count == 0;
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (await picker.PickFolderAsync(Strings.PickSourceFolderTitle) is not { } path)
            return;
        Problem = await folders.AddAsync(path, includeSubfolders: false) is null
            ? string.Format(Strings.FolderAlreadyAdded, path)
            : string.Empty;
        await ScanAsync();
    }

    public async Task SetIncludeSubfoldersAsync(SourceFolderItemViewModel item, bool include)
    {
        await folders.SetIncludeSubfoldersAsync(item.Folder, include);
        await ScanAsync();
    }

    // At once, without a question (#135): the row goes first, then its clips leave the library.
    public async Task RemoveAsync(SourceFolderItemViewModel item)
    {
        Folders.Remove(item);
        IsEmpty = Folders.Count == 0;
        await folders.RemoveAsync(item.Folder);
        await scans.RequestAsync(ScanTrigger.Rescan);
    }

    // A scan also brings up the first-scan question for a new folder (MainWindowViewModel).
    private async Task ScanAsync()
    {
        await scans.RequestAsync(ScanTrigger.Rescan);
        await LoadAsync();
    }
}
