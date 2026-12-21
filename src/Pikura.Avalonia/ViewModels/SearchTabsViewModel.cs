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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroup))]
    [NotifyPropertyChangedFor(nameof(GroupBrush))]
    private TabGroup? _group;
    [ObservableProperty] private bool _isGroupFirst;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisibleInStrip))]
    private bool _isHiddenByCollapse;

    public string? GroupId { get; set; }
    public bool HasGroup => Group != null;
    public global::Avalonia.Media.IBrush? GroupBrush => Group?.Brush;
    public bool IsVisibleInStrip => !IsHiddenByCollapse;
    internal void NotifyGroupBrushChanged() => OnPropertyChanged(nameof(GroupBrush));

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
    public ObservableCollection<TabGroup> TabGroups { get; } = [];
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
        foreach (var g in settings.Current.SearchTabGroups)
        {
            if (!string.IsNullOrWhiteSpace(g.Id))
                TabGroups.Add(new TabGroup { Id = g.Id, Name = g.Name, ColorHex = g.ColorHex, IsCollapsed = g.IsCollapsed });
        }
        foreach (var entry in settings.Current.SearchTabs.Take(MaxTabs))
        {
            var tab = CreateTab();
            tab.Vm.RestoreTab(entry);
            tab.GroupId = string.IsNullOrWhiteSpace(entry.GroupId) ? null : entry.GroupId;
            Tabs.Add(tab);
        }
        if (Tabs.Count == 0) Tabs.Add(CreateTab());
        _selectedTab = Tabs[Math.Clamp(settings.Current.SelectedSearchTab, 0, Tabs.Count - 1)];
        _selectedTab.IsSelected = true;
        RefreshTabGroupLayout();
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
        RefreshTabGroupLayout();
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
        RefreshTabGroupLayout();
        Save();
    }

    public TabGroup CreateTabGroup(SearchTab tab, string? name = null, string? colorHex = null)
    {
        var color = colorHex ?? TabGroup.Palette[TabGroups.Count % TabGroup.Palette.Length].Hex;
        var group = new TabGroup
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"Group {TabGroups.Count + 1}" : name.Trim(),
            ColorHex = color,
        };
        TabGroups.Add(group);
        tab.GroupId = group.Id;
        tab.Group = group;
        RefreshTabGroupLayout();
        Save();
        return group;
    }

    public void AddTabToGroup(SearchTab tab, TabGroup group)
    {
        tab.GroupId = group.Id;
        tab.Group = group;
        var lastMemberIdx = -1;
        for (int i = 0; i < Tabs.Count; i++)
            if (!ReferenceEquals(Tabs[i], tab) && Tabs[i].GroupId == group.Id)
                lastMemberIdx = i;
        var curIdx = Tabs.IndexOf(tab);
        if (lastMemberIdx >= 0 && curIdx >= 0 && curIdx != lastMemberIdx + 1)
        {
            var target = curIdx < lastMemberIdx ? lastMemberIdx : lastMemberIdx + 1;
            Tabs.Move(curIdx, target);
        }
        RefreshTabGroupLayout();
        Save();
    }

    public void RemoveTabFromGroup(SearchTab tab)
    {
        tab.GroupId = null;
        tab.Group = null;
        RefreshTabGroupLayout();
        Save();
    }

    public void ToggleTabGroupCollapse(TabGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        RefreshTabGroupLayout();
        Save();
    }

    public void RenameTabGroup(TabGroup group, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        group.Name = newName.Trim();
        Save();
    }

    public void RecolorTabGroup(TabGroup group, string colorHex)
    {
        group.ColorHex = colorHex;
        foreach (var t in Tabs.Where(t => ReferenceEquals(t.Group, group)))
            t.NotifyGroupBrushChanged();
        Save();
    }

    public void UngroupTabGroup(TabGroup group)
    {
        foreach (var t in Tabs.Where(t => t.GroupId == group.Id))
        {
            t.GroupId = null;
            t.Group = null;
        }
        TabGroups.Remove(group);
        RefreshTabGroupLayout();
        Save();
    }

    public void CloseTabGroup(TabGroup group)
    {
        var members = Tabs.Where(t => t.GroupId == group.Id).ToList();
        TabGroups.Remove(group);
        if (members.Count > 0) Close(members, members[0]);
        else Save();
    }

    private void RefreshTabGroupLayout()
    {
        if (TabGroups == null || Tabs == null) return;
        var byId = TabGroups.ToDictionary(g => g.Id);
        var seen = new System.Collections.Generic.HashSet<string>();
        var counts = new System.Collections.Generic.Dictionary<string, int>();
        foreach (var t in Tabs)
        {
            if (t.GroupId != null && byId.TryGetValue(t.GroupId, out var g))
            {
                t.Group = g;
                counts[g.Id] = counts.TryGetValue(g.Id, out var c) ? c + 1 : 1;
            }
            else
            {
                t.GroupId = null;
                t.Group = null;
            }
        }
        foreach (var empty in TabGroups.Where(g => !counts.ContainsKey(g.Id)).ToList())
            TabGroups.Remove(empty);
        foreach (var g in TabGroups)
            g.MemberCount = counts.TryGetValue(g.Id, out var c) ? c : 0;

        foreach (var t in Tabs)
        {
            if (t.Group is { } g)
            {
                t.IsGroupFirst = seen.Add(g.Id);
                t.IsHiddenByCollapse = g.IsCollapsed && !t.IsSelected;
            }
            else
            {
                t.IsGroupFirst = false;
                t.IsHiddenByCollapse = false;
            }
        }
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
        s.SearchTabs = Tabs.Select(t =>
        {
            var e = t.Vm.ToTabEntry();
            e.GroupId = t.Group?.Id ?? t.GroupId;
            return e;
        }).ToList();
        s.SearchTabGroups = TabGroups.Select(g => new TabGroupEntry
        {
            Id = g.Id, Name = g.Name, ColorHex = g.ColorHex, IsCollapsed = g.IsCollapsed
        }).ToList();
        s.SelectedSearchTab = Tabs.IndexOf(SelectedTab);
    });
}
