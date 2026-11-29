using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Core.Services;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.ViewModels;

/// <summary>One Search tab: its own query, filters, results and scroll position.</summary>
public partial class SearchTab : ObservableObject
{
    public GlobalSearchViewModel Vm { get; }
    [ObservableProperty] private bool _isSelected;
    internal DateTime HiddenAt { get; set; } = DateTime.MaxValue;
    internal bool ThumbnailsReleased { get; set; }

    public SearchTab(GlobalSearchViewModel vm)
    {
        Vm = vm;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GlobalSearchViewModel.TabQuery)) OnPropertyChanged(nameof(Header));
        };
    }

    public string Header => string.IsNullOrWhiteSpace(Vm.TabQuery) ? LocalizationService.Instance["Search_NewTab"] : Vm.TabQuery;
}

/// <summary>The tabs of the Search page. <see cref="Active"/> is what <c>AppServices.Get&lt;GlobalSearchViewModel&gt;()</c> returns.</summary>
public partial class SearchTabsViewModel : ObservableObject
{
    public const int MaxTabs = 10;
    private static readonly TimeSpan ReleaseThumbnailsAfter = TimeSpan.FromMinutes(2);

    private readonly PixivClient _client;
    private readonly PixivImageLoader _imageLoader;
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _releaseTimer;

    public ObservableCollection<SearchTab> Tabs { get; } = [];
    [ObservableProperty] private SearchTab _selectedTab;

    public GlobalSearchViewModel Active => SelectedTab.Vm;
    public bool CanAddTab => Tabs.Count < MaxTabs;
    public string AddTabTip => CanAddTab
        ? LocalizationService.Instance["Search_NewTabTip"]
        : LocalizationService.F("Search_TabLimit", MaxTabs);

    public SearchTabsViewModel(PixivClient client, PixivImageLoader imageLoader, SettingsService settings)
    {
        _client = client;
        _imageLoader = imageLoader;
        _settings = settings;
        foreach (var entry in settings.Current.SearchTabs.Take(MaxTabs))
        {
            var tab = CreateTab();
            tab.Vm.RestoreTab(entry);
            Tabs.Add(tab);
        }
        if (Tabs.Count == 0) Tabs.Add(CreateTab());
        _selectedTab = Tabs[Math.Clamp(settings.Current.SelectedSearchTab, 0, Tabs.Count - 1)];
        _selectedTab.IsSelected = true;
        Tabs.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanAddTab));
            OnPropertyChanged(nameof(AddTabTip));
        };
        _releaseTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => ReleaseHiddenThumbnails());
        _releaseTimer.Start();
    }

    private SearchTab CreateTab()
    {
        var vm = new GlobalSearchViewModel(_client, _imageLoader, _settings);
        vm.Searched += Save;
        return new SearchTab(vm);
    }

    partial void OnSelectedTabChanging(SearchTab value)
    {
        if (_selectedTab is { } old)
        {
            old.IsSelected = false;
            old.HiddenAt = DateTime.UtcNow;
        }
    }

    partial void OnSelectedTabChanged(SearchTab value)
    {
        value.IsSelected = true;
        value.HiddenAt = DateTime.MaxValue;
        OnPropertyChanged(nameof(Active));
        EnsureLoaded();
        Save();
    }

    /// <summary>Runs a restored tab's search, or reloads thumbnails dropped while it was hidden.</summary>
    public void EnsureLoaded()
    {
        var tab = SelectedTab;
        if (tab.ThumbnailsReleased)
        {
            tab.ThumbnailsReleased = false;
            tab.Vm.ReloadThumbnails();
        }
        if (tab.Vm.PendingSearch)
        {
            tab.Vm.PendingSearch = false;
            _ = tab.Vm.SearchAsync();
        }
    }

    /// <summary>Opens a blank tab after the current one. At the limit, returns the current tab instead.</summary>
    public SearchTab AddTab()
    {
        if (!CanAddTab) return SelectedTab;
        var tab = CreateTab();
        Tabs.Insert(Tabs.IndexOf(SelectedTab) + 1, tab);
        SelectedTab = tab;
        return tab;
    }

    [RelayCommand] private void NewTab() => AddTab();
    [RelayCommand] private void SelectTab(SearchTab tab) => SelectedTab = tab;
    [RelayCommand] public void CloseTab(SearchTab tab) => Close([tab], tab);
    public void CloseOtherTabs(SearchTab keep) => Close(Tabs.Where(t => t != keep).ToList(), keep);
    public void CloseTabsToRight(SearchTab tab) => Close(Tabs.Skip(Tabs.IndexOf(tab) + 1).ToList(), tab);

    private void Close(System.Collections.Generic.IReadOnlyList<SearchTab> closing, SearchTab anchor)
    {
        if (closing.Count == 0) return;
        if (closing.Count == Tabs.Count) Tabs.Insert(0, CreateTab());
        if (closing.Contains(SelectedTab))
        {
            var remaining = Tabs.Where(t => !closing.Contains(t)).ToList();
            var index = Tabs.IndexOf(SelectedTab);
            SelectedTab = !closing.Contains(anchor) ? anchor
                : remaining.LastOrDefault(t => Tabs.IndexOf(t) < index) ?? remaining[0];
        }
        foreach (var tab in closing)
        {
            Tabs.Remove(tab);
            tab.Vm.Searched -= Save;
            tab.Vm.Detach();
        }
        Save();
    }

    private void ReleaseHiddenThumbnails()
    {
        var cutoff = DateTime.UtcNow - ReleaseThumbnailsAfter;
        foreach (var tab in Tabs)
        {
            if (tab.IsSelected || tab.ThumbnailsReleased || tab.HiddenAt > cutoff) continue;
            tab.Vm.ReleaseThumbnails();
            tab.ThumbnailsReleased = true;
        }
    }

    private void Save() => _settings.Update(s =>
    {
        s.SearchTabs = Tabs.Select(t => t.Vm.ToTabEntry()).ToList();
        s.SelectedSearchTab = Tabs.IndexOf(SelectedTab);
    });
}
