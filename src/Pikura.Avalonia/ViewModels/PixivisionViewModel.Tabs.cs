using CommunityToolkit.Mvvm.ComponentModel;
using Pikura.Core.Models;
using Pikura.Core.Settings;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Pikura.Avalonia.ViewModels;

/// <summary>One open Pixivision article tab with optional Chrome-style colored collapsible TabGroup.</summary>
public partial class PixivisionArticleTab : ObservableObject
{
    public long ArticleId { get; init; }
    public required PixivisionArticleCardViewModel Summary { get; init; }

    [ObservableProperty] private string _title = string.Empty;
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
}

public partial class PixivisionViewModel
{
    public ObservableCollection<PixivisionArticleTab> OpenArticleTabs { get; } = [];
    public ObservableCollection<TabGroup> ArticleTabGroups { get; } = [];

    public bool HasOpenArticleTabs => OpenArticleTabs.Count > 0;
    private bool _isRestoringArticleTabs;

    private void InitArticleTabs()
    {
        var s = _settingsService?.Current;
        if (s == null) return;
        _isRestoringArticleTabs = true;
        try
        {
            foreach (var g in s.PixivisionTabGroups)
            {
                if (!string.IsNullOrWhiteSpace(g.Id))
                    ArticleTabGroups.Add(new TabGroup { Id = g.Id, Name = g.Name, ColorHex = g.ColorHex, IsCollapsed = g.IsCollapsed });
            }
            foreach (var e in s.PixivisionArticleTabs)
            {
                if (e.ArticleId <= 0) continue;
                var summary = new PixivisionArticleCardViewModel(new PixivisionArticleSummary
                {
                    Id = e.ArticleId,
                    Title = e.Title,
                    ThumbnailUrl = e.ThumbnailUrl,
                });
                OpenArticleTabs.Add(new PixivisionArticleTab
                {
                    ArticleId = e.ArticleId,
                    Summary = summary,
                    Title = string.IsNullOrWhiteSpace(e.Title) ? $"Article #{e.ArticleId}" : e.Title,
                    GroupId = string.IsNullOrWhiteSpace(e.GroupId) ? null : e.GroupId,
                });
            }
            RefreshArticleTabGroupLayout();
            OnPropertyChanged(nameof(HasOpenArticleTabs));
        }
        finally
        {
            _isRestoringArticleTabs = false;
        }
    }

    private void SaveArticleTabs()
    {
        if (_isRestoringArticleTabs || _settingsService == null) return;
        var tabs = OpenArticleTabs.Select(t => new PixivisionArticleTabEntry
        {
            ArticleId = t.ArticleId,
            Title = t.Title,
            ThumbnailUrl = t.Summary.ThumbnailUrl,
            GroupId = t.Group?.Id ?? t.GroupId,
        }).ToList();
        var groups = ArticleTabGroups.Select(g => new TabGroupEntry
        {
            Id = g.Id,
            Name = g.Name,
            ColorHex = g.ColorHex,
            IsCollapsed = g.IsCollapsed,
        }).ToList();
        _settingsService.Update(s =>
        {
            s.PixivisionArticleTabs = tabs;
            s.PixivisionTabGroups = groups;
        });
    }

    internal void RegisterOpenArticleTab(PixivisionArticleCardViewModel summary, bool select = true)
    {
        var existing = OpenArticleTabs.FirstOrDefault(t => t.ArticleId == summary.Id);
        if (existing == null)
        {
            existing = new PixivisionArticleTab
            {
                ArticleId = summary.Id,
                Summary = summary,
                Title = string.IsNullOrWhiteSpace(summary.Title) ? $"Article #{summary.Id}" : summary.Title,
            };
            OpenArticleTabs.Add(existing);
            OnPropertyChanged(nameof(HasOpenArticleTabs));
        }
        else if (!string.IsNullOrWhiteSpace(summary.Title))
        {
            existing.Title = summary.Title;
        }

        if (select)
        {
            foreach (var t in OpenArticleTabs)
                t.IsSelected = ReferenceEquals(t, existing);
        }
        RefreshArticleTabGroupLayout();
    }

    internal void SyncActiveArticleTabHighlight(long articleId)
    {
        if (OpenArticleTabs == null || OpenArticleTabs.Count == 0) return;
        foreach (var t in OpenArticleTabs)
            t.IsSelected = t.ArticleId == articleId;
        RefreshArticleTabGroupLayout();
    }

    public void OpenArticleInNewTab(PixivisionArticleCardViewModel summary, bool activate)
    {
        // Preserve the currently open article as a tab too so you don't lose it when opening a related article in a new tab.
        if (IsViewingArticle && _currentArticleSummary != null && _currentArticleSummary.Id != summary.Id)
            RegisterOpenArticleTab(_currentArticleSummary, select: !activate);
        RegisterOpenArticleTab(summary, select: activate);
        if (activate)
            _ = OpenArticleAsync(summary);
    }

    public void SelectArticleTab(PixivisionArticleTab tab)
    {
        if (IsViewingArticle && CurrentArticleId == tab.ArticleId) return;
        _ = OpenArticleAsync(tab.Summary);
    }

    public void CloseArticleTab(PixivisionArticleTab tab) => CloseArticleTabs([tab]);

    public void CloseOtherArticleTabs(PixivisionArticleTab keep) =>
        CloseArticleTabs(OpenArticleTabs.Where(t => !ReferenceEquals(t, keep)).ToList());

    private void CloseArticleTabs(IReadOnlyList<PixivisionArticleTab> closing)
    {
        if (closing.Count == 0) return;
        var closingActive = IsViewingArticle && closing.Any(t => t.ArticleId == CurrentArticleId);
        var activeIdx = closingActive ? OpenArticleTabs.ToList().FindIndex(t => t.ArticleId == CurrentArticleId) : -1;

        foreach (var t in closing) OpenArticleTabs.Remove(t);
        OnPropertyChanged(nameof(HasOpenArticleTabs));
        RefreshArticleTabGroupLayout();

        if (closingActive)
        {
            if (OpenArticleTabs.Count > 0)
            {
                var next = OpenArticleTabs[Math.Clamp(activeIdx, 0, OpenArticleTabs.Count - 1)];
                _ = OpenArticleAsync(next.Summary);
            }
            else
            {
                IsViewingArticle = false;
                CurrentArticleId = 0;
            }
        }
    }

    public TabGroup CreateArticleTabGroup(PixivisionArticleTab tab, string? name = null, string? colorHex = null)
    {
        var color = colorHex ?? TabGroup.Palette[ArticleTabGroups.Count % TabGroup.Palette.Length].Hex;
        var group = new TabGroup
        {
            Name = string.IsNullOrWhiteSpace(name) ? $"Group {ArticleTabGroups.Count + 1}" : name.Trim(),
            ColorHex = color,
        };
        ArticleTabGroups.Add(group);
        tab.GroupId = group.Id;
        tab.Group = group;
        RefreshArticleTabGroupLayout();
        return group;
    }

    public void AddArticleTabToGroup(PixivisionArticleTab tab, TabGroup group)
    {
        tab.GroupId = group.Id;
        tab.Group = group;
        var lastMemberIdx = -1;
        for (int i = 0; i < OpenArticleTabs.Count; i++)
            if (!ReferenceEquals(OpenArticleTabs[i], tab) && OpenArticleTabs[i].GroupId == group.Id)
                lastMemberIdx = i;
        var curIdx = OpenArticleTabs.IndexOf(tab);
        if (lastMemberIdx >= 0 && curIdx >= 0 && curIdx != lastMemberIdx + 1)
        {
            var target = curIdx < lastMemberIdx ? lastMemberIdx : lastMemberIdx + 1;
            OpenArticleTabs.Move(curIdx, target);
        }
        RefreshArticleTabGroupLayout();
    }

    public void RemoveArticleTabFromGroup(PixivisionArticleTab tab)
    {
        tab.GroupId = null;
        tab.Group = null;
        RefreshArticleTabGroupLayout();
    }

    public void ToggleArticleTabGroupCollapse(TabGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        RefreshArticleTabGroupLayout();
    }

    public void RenameArticleTabGroup(TabGroup group, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        group.Name = newName.Trim();
        SaveArticleTabs();
    }

    public void RecolorArticleTabGroup(TabGroup group, string colorHex)
    {
        group.ColorHex = colorHex;
        foreach (var t in OpenArticleTabs.Where(t => ReferenceEquals(t.Group, group)))
            t.NotifyGroupBrushChanged();
        SaveArticleTabs();
    }

    public void UngroupArticleTabGroup(TabGroup group)
    {
        foreach (var t in OpenArticleTabs.Where(t => t.GroupId == group.Id))
        {
            t.GroupId = null;
            t.Group = null;
        }
        ArticleTabGroups.Remove(group);
        RefreshArticleTabGroupLayout();
    }

    public void CloseArticleTabGroup(TabGroup group)
    {
        var members = OpenArticleTabs.Where(t => t.GroupId == group.Id).ToList();
        ArticleTabGroups.Remove(group);
        if (members.Count > 0) CloseArticleTabs(members);
    }

    private void RefreshArticleTabGroupLayout()
    {
        if (ArticleTabGroups == null || OpenArticleTabs == null) return;
        var byId = ArticleTabGroups.ToDictionary(g => g.Id);
        var seen = new HashSet<string>();
        var counts = new Dictionary<string, int>();
        foreach (var t in OpenArticleTabs)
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
        foreach (var empty in ArticleTabGroups.Where(g => !counts.ContainsKey(g.Id)).ToList())
            ArticleTabGroups.Remove(empty);
        foreach (var g in ArticleTabGroups)
            g.MemberCount = counts.TryGetValue(g.Id, out var c) ? c : 0;

        foreach (var t in OpenArticleTabs)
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
        SaveArticleTabs();
    }
}
