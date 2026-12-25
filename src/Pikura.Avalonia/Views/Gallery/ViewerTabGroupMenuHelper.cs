using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Pikura.Avalonia.Controls;
using Pikura.Avalonia.ViewModels;

namespace Pikura.Avalonia.Views.Gallery;

/// <summary>
/// Shared helper that injects an "Add to tab group" submenu into any artwork card's
/// right-click ContextMenu (Rankings, Gallery, Search, Pixivision, Discover, Collections,
/// History, and the inline viewer image), plus a shared multi-group dialog.
/// </summary>
internal static class ViewerTabGroupMenuHelper
{
    private const string MenuTag = "AddToTabGroupMenu";

    private static bool _trackerInstalled;
    private static readonly List<object> _lastRightClickDataContexts = [];
    private static DateTime _lastRightClickUtc;
    private static WeakReference<ContextMenu>? _activeContextMenu;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>
    /// Returns true only if Ctrl is genuinely held down right now (guards against stale/stuck
    /// Avalonia KeyModifiers after window focus changes or OS hotkeys like Win+Shift+S).
    /// </summary>
    public static bool IsCtrlPressed(KeyModifiers eventModifiers)
    {
        if (!eventModifiers.HasFlag(KeyModifiers.Control)) return false;
        return !OperatingSystem.IsWindows() || (GetAsyncKeyState(0x11) & 0x8000) != 0;
    }

    /// <summary>
    /// Returns true only if Shift is genuinely held down right now (guards against stale/stuck
    /// Avalonia KeyModifiers after window focus changes or OS hotkeys like Win+Shift+S).
    /// </summary>
    public static bool IsShiftPressed(KeyModifiers eventModifiers)
    {
        if (!eventModifiers.HasFlag(KeyModifiers.Shift)) return false;
        return !OperatingSystem.IsWindows() || (GetAsyncKeyState(0x10) & 0x8000) != 0;
    }

    /// <summary>
    /// Installs a single TopLevel Tunnel pointer tracker + global ContextMenu opener guard so:
    /// 1) <see cref="ResolveCard{T}"/> always knows the exact visual/DataContext under the cursor
    ///    before Avalonia's <c>ContextMenu.Opening</c> fires (even on first right-click after scrolling).
    /// 2) At most one <see cref="ContextMenu"/> can ever be open at a time, and clicking anywhere
    ///    outside an open menu cleanly dismisses it (preventing duplicate/orphaned popups).
    /// </summary>
    public static void EnsureRightClickTrackerInstalled()
    {
        if (_trackerInstalled) return;
        _trackerInstalled = true;

        MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) =>
        {
            if (_activeContextMenu != null && _activeContextMenu.TryGetTarget(out var prev) &&
                !ReferenceEquals(prev, menu) && prev.IsOpen)
            {
                prev.Close();
            }
            _activeContextMenu = new WeakReference<ContextMenu>(menu);
        });

        InputElement.KeyDownEvent.AddClassHandler<TopLevel>(
            (_, e) =>
            {
                if (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
                    _lastRightClickDataContexts.Clear();
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);

        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(
            (topLevel, e) =>
            {
                bool insideMenu = false;
                if (e.Source is Visual src)
                {
                    for (Visual? cur = src; cur != null; cur = cur.GetVisualParent())
                    {
                        if (cur is ContextMenu or MenuItem or global::Avalonia.Controls.Primitives.PopupRoot)
                        {
                            insideMenu = true;
                            break;
                        }
                    }
                }

                // Dismiss any previously open ContextMenu when clicking away or right-clicking another target.
                if (!insideMenu && _activeContextMenu != null &&
                    _activeContextMenu.TryGetTarget(out var openMenu) && openMenu.IsOpen)
                {
                    openMenu.Close();
                }

                if (!e.GetCurrentPoint(topLevel).Properties.IsRightButtonPressed) return;
                _lastRightClickDataContexts.Clear();
                _lastRightClickUtc = DateTime.UtcNow;
                if (e.Source is Visual v)
                {
                    for (Visual? cur = v; cur != null; cur = cur.GetVisualParent())
                    {
                        if (cur is Control { DataContext: { } dc } && !_lastRightClickDataContexts.Contains(dc))
                            _lastRightClickDataContexts.Add(dc);
                    }
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    /// <summary>
    /// Resolves the card DataContext from a ContextMenu during <c>Opening</c>,
    /// preferring the exact visual chain from the just-pressed right-click and falling back
    /// to <see cref="Control.DataContext"/>, <see cref="ContextMenu.PlacementTarget"/>,
    /// its visual ancestors, and child menu items.
    /// </summary>
    public static T? ResolveCard<T>(ContextMenu? menu) where T : class
    {
        EnsureRightClickTrackerInstalled();
        if ((DateTime.UtcNow - _lastRightClickUtc).TotalSeconds <= 2.0)
        {
            foreach (var dc in _lastRightClickDataContexts)
                if (dc is T hit) return hit;
        }
        if (menu == null) return null;
        if (menu.DataContext is T direct) return direct;
        if (menu.PlacementTarget is Control pt)
        {
            if (pt.DataContext is T ptCard) return ptCard;
            for (var p = pt.Parent; p != null; p = p.Parent)
                if (p is Control c && c.DataContext is T anc) return anc;
        }
        foreach (var item in menu.Items)
            if (item is Control itemCtrl && itemCtrl.DataContext is T itemCard) return itemCard;
        return null;
    }

    public static void InjectAddToTabGroupMenu(
        ContextMenu? menu,
        Control ownerControl,
        GalleryViewModel? galleryVm,
        IReadOnlyList<ArtworkCardViewModel> cards,
        IReadOnlyList<ArtworkCardViewModel>? navList = null,
        string source = "Gallery",
        Action? afterAdd = null)
    {
        if (menu == null || galleryVm == null) return;

        // Remove any previously injected dynamic item so repeated openings stay fresh.
        for (int i = menu.Items.Count - 1; i >= 0; i--)
        {
            if (menu.Items[i] is MenuItem existing && existing.Tag as string == MenuTag)
                menu.Items.RemoveAt(i);
        }

        if (cards.Count == 0) return;

        var header = cards.Count > 1
            ? $"Add {cards.Count} artworks to tab group"
            : "Add to tab group";

        var submenu = new MenuItem
        {
            Header = header,
            Tag = MenuTag,
            Icon = new AppIcon { Icon = "Folder", Size = 14 }
        };

        PopulateAddToTabGroupItems(submenu.Items, ownerControl, galleryVm, cards, navList, source, afterAdd);

        // Insert right after "Open in New Tab" when present, otherwise near the top.
        int insertAt = -1;
        for (int i = 0; i < menu.Items.Count; i++)
        {
            if (menu.Items[i] is MenuItem mi && mi.Header is string h &&
                h.Contains("New Tab", StringComparison.OrdinalIgnoreCase))
            {
                insertAt = i + 1;
                break;
            }
        }
        if (insertAt < 0)
            insertAt = Math.Min(2, menu.Items.Count);

        menu.Items.Insert(insertAt, submenu);
    }

    /// <summary>Opens a top-bar dropdown menu for adding the given artworks to new/existing/multiple viewer tab groups.</summary>
    public static void OpenAddToTabGroupMenu(
        Control anchor,
        Control ownerControl,
        GalleryViewModel? galleryVm,
        IReadOnlyList<ArtworkCardViewModel> cards,
        IReadOnlyList<ArtworkCardViewModel>? navList = null,
        string source = "Gallery",
        Action? afterAdd = null)
    {
        if (galleryVm == null || cards.Count == 0) return;
        var menu = new ContextMenu();
        PopulateAddToTabGroupItems(menu.Items, ownerControl, galleryVm, cards, navList, source, afterAdd);
        menu.Open(anchor);
    }

    private static void PopulateAddToTabGroupItems(
        ItemCollection items,
        Control ownerControl,
        GalleryViewModel galleryVm,
        IReadOnlyList<ArtworkCardViewModel> cards,
        IReadOnlyList<ArtworkCardViewModel>? navList,
        string source,
        Action? afterAdd)
    {
        var newRandom = new MenuItem { Header = "New group (random color)" };
        newRandom.Click += (_, _) =>
        {
            var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source);
            if (tabs.Count > 0)
            {
                var group = galleryVm.CreateViewerTabGroupForTabs(tabs);
                galleryVm.ActivateTabInGroup(tabs[0], group);
                afterAdd?.Invoke();
            }
        };
        items.Add(newRandom);

        var newCustom = new MenuItem { Header = "New group (choose name & color…)" };
        newCustom.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(ownerControl) is not Window top) return;
            var singleName = cards.Count == 1 ? cards[0].Title : null;
            var defaultName = TabGroup.ResolveDefaultName(galleryVm.ViewerTabGroups, null, singleName);
            var defaultColor = TabGroup.PickRandomColor(galleryVm.ViewerTabGroups);
            var res = await GalleryView.ShowNewGroupDialogAsync(top, defaultName, defaultColor);
            if (res is { } picked)
            {
                var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source);
                if (tabs.Count > 0)
                {
                    var group = galleryVm.CreateViewerTabGroupForTabs(tabs, picked.Name, picked.ColorHex);
                    galleryVm.ActivateTabInGroup(tabs[0], group);
                    afterAdd?.Invoke();
                }
            }
        };
        items.Add(newCustom);

        var multiItem = new MenuItem { Header = "Add to multiple groups…" };
        multiItem.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(ownerControl) is not Window top) return;
            var singleName = cards.Count == 1 ? cards[0].Title : null;
            var res = await ShowMultiGroupDialogAsync(top, galleryVm, singleName);
            if (res == null) return;

            ViewerTab? firstTab = null;
            TabGroup? firstGroup = null;

            foreach (var targetGroup in res.SelectedGroups)
            {
                var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source, targetGroup.Id, allowDuplicateInSameGroup: true);
                if (tabs.Count > 0)
                {
                    galleryVm.AddViewerTabsToGroup(tabs, targetGroup);
                    firstTab ??= tabs[0];
                    firstGroup ??= targetGroup;
                }
            }

            if (res.CreateNewGroup)
            {
                var newNames = (res.NewGroupName ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (newNames.Length == 0) newNames = [string.Empty];

                for (int i = 0; i < newNames.Length; i++)
                {
                    var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source, allowDuplicateInSameGroup: true);
                    if (tabs.Count > 0)
                    {
                        var color = i == 0 ? res.NewGroupColorHex : TabGroup.PickRandomColor(galleryVm.ViewerTabGroups);
                        var name = string.IsNullOrWhiteSpace(newNames[i]) ? null : newNames[i];
                        var created = galleryVm.CreateViewerTabGroupForTabs(tabs, name, color);
                        firstTab ??= tabs[0];
                        firstGroup ??= created;
                    }
                }
            }

            if (firstTab != null && firstGroup != null)
            {
                galleryVm.ActivateTabInGroup(firstTab, firstGroup);
                afterAdd?.Invoke();
            }
        };
        items.Add(multiItem);

        if (galleryVm.ViewerTabGroups.Count > 0)
        {
            items.Add(new Separator());
            foreach (var group in galleryVm.ViewerTabGroups.ToList())
            {
                var captured = group;
                var alreadyHas = cards.Count == 1 &&
                    galleryVm.ViewerTabs.Any(t => !t.IsCollage && t.Card?.Id == cards[0].Id && t.GroupId == group.Id);
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new Border
                        {
                            Width = 10,
                            Height = 10,
                            CornerRadius = new CornerRadius(5),
                            Background = group.Brush,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = alreadyHas ? $"{group.DisplayName}  (copy)" : group.DisplayName,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                };
                var item = new MenuItem { Header = row };
                item.Click += (_, _) =>
                {
                    var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source, captured.Id, allowDuplicateInSameGroup: true);
                    if (tabs.Count > 0)
                    {
                        galleryVm.AddViewerTabsToGroup(tabs, captured);
                        galleryVm.ActivateTabInGroup(tabs[0], captured);
                        afterAdd?.Invoke();
                    }
                };
                items.Add(item);
            }
        }
    }

    internal sealed record MultiGroupSelection(
        List<TabGroup> SelectedGroups,
        bool CreateNewGroup,
        string? NewGroupName,
        string? NewGroupColorHex);

    /// <summary>
    /// Dialog letting the user check multiple existing groups (and optionally create a new group)
    /// to copy/add artwork(s) or tab(s) into all of them at once.
    /// </summary>
    internal static Task<MultiGroupSelection?> ShowMultiGroupDialogAsync(
        Window owner,
        GalleryViewModel galleryVm,
        string? singleItemName = null)
        => ShowMultiGroupDialogAsync(owner, galleryVm.ViewerTabGroups.ToList(), singleItemName);

    internal static async Task<MultiGroupSelection?> ShowMultiGroupDialogAsync(
        Window owner,
        IReadOnlyList<TabGroup> groups,
        string? singleItemName = null)
    {
        var checkMap = new List<(CheckBox Box, TabGroup Group)>();
        var listPanel = new StackPanel { Spacing = 6 };
        foreach (var g in groups)
        {
            var cb = new CheckBox
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new Border
                        {
                            Width = 10, Height = 10,
                            CornerRadius = new CornerRadius(5),
                            Background = g.Brush,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = g.DisplayName,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                }
            };
            checkMap.Add((cb, g));
            listPanel.Children.Add(cb);
        }

        var chosenHex = TabGroup.PickRandomColor(groups);
        var defaultNewName = TabGroup.ResolveDefaultName(groups, null, singleItemName);

        var newGroupCheck = new CheckBox
        {
            Content = "Create new group(s) (comma-separated for multiple):",
            IsChecked = groups.Count == 0
        };
        var newNameBox = new TextBox
        {
            Text = defaultNewName,
            PlaceholderText = "Group A, Group B",
            IsEnabled = groups.Count == 0,
            MinWidth = 180
        };
        var swatch = new Border
        {
            Width = 22, Height = 22,
            CornerRadius = new CornerRadius(5),
            Background = Brush.Parse(chosenHex),
            VerticalAlignment = VerticalAlignment.Center
        };
        var pickColorBtn = new Button
        {
            Content = "Color…",
            IsEnabled = groups.Count == 0,
            Padding = new Thickness(8, 3)
        };
        newGroupCheck.IsCheckedChanged += (_, _) =>
        {
            var on = newGroupCheck.IsChecked == true;
            newNameBox.IsEnabled = on;
            pickColorBtn.IsEnabled = on;
        };

        MultiGroupSelection? result = null;
        var okBtn = new Button { Content = "Add to groups", IsDefault = true };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var newGroupRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { newNameBox, swatch, pickColorBtn }
        };

        var dlg = new Window
        {
            Title = "Add to multiple tab groups",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Select every group to add/copy into:",
                        FontWeight = FontWeight.SemiBold
                    },
                    new ScrollViewer
                    {
                        MaxHeight = 200,
                        Content = listPanel
                    },
                    new Separator(),
                    newGroupCheck,
                    newGroupRow,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, okBtn }
                    }
                }
            }
        };

        pickColorBtn.Click += async (_, _) =>
        {
            var picked = await GalleryView.ShowGroupColorPickerDialogAsync(dlg, chosenHex);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                chosenHex = picked;
                swatch.Background = Brush.Parse(chosenHex);
            }
        };

        okBtn.Click += (_, _) =>
        {
            var selected = checkMap.Where(x => x.Box.IsChecked == true).Select(x => x.Group).ToList();
            var createNew = newGroupCheck.IsChecked == true;
            if (selected.Count > 0 || createNew)
                result = new MultiGroupSelection(selected, createNew, newNameBox.Text, chosenHex);
            dlg.Close();
        };
        cancelBtn.Click += (_, _) => dlg.Close();

        await dlg.ShowDialog(owner);
        return result;
    }
}
