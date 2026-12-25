using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Pikura.Avalonia.ViewModels;

namespace Pikura.Avalonia.Views.Gallery;

/// <summary>
/// Shared helper that injects an "Add to tab group" submenu into any artwork card's
/// right-click ContextMenu (Rankings, Gallery, Search, Pixivision, Discover, Collections,
/// History, and the inline viewer image).
/// </summary>
internal static class ViewerTabGroupMenuHelper
{
    private const string MenuTag = "AddToTabGroupMenu";

    /// <summary>
    /// Resolves the card DataContext from a ContextMenu during <c>Opening</c>,
    /// checking <see cref="Control.DataContext"/>, <see cref="ContextMenu.PlacementTarget"/>,
    /// and its visual ancestors so shared <c>StaticResource</c> menus always find the card.
    /// </summary>
    public static T? ResolveCard<T>(ContextMenu? menu) where T : class
    {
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
        };

        var newRandom = new MenuItem { Header = "New group (random color)" };
        newRandom.Click += (_, _) =>
        {
            var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source);
            if (tabs.Count > 0)
            {
                galleryVm.CreateViewerTabGroupForTabs(tabs);
                afterAdd?.Invoke();
            }
        };
        submenu.Items.Add(newRandom);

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
                    galleryVm.CreateViewerTabGroupForTabs(tabs, picked.Name, picked.ColorHex);
                    afterAdd?.Invoke();
                }
            }
        };
        submenu.Items.Add(newCustom);

        if (galleryVm.ViewerTabGroups.Count > 0)
        {
            submenu.Items.Add(new Separator());
            foreach (var group in galleryVm.ViewerTabGroups.ToList())
            {
                var captured = group;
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
                            Text = group.DisplayName,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                };
                var item = new MenuItem { Header = row };
                item.Click += (_, _) =>
                {
                    var tabs = galleryVm.EnsureViewerTabsForCards(cards, navList, source);
                    if (tabs.Count > 0)
                    {
                        galleryVm.AddViewerTabsToGroup(tabs, captured);
                        afterAdd?.Invoke();
                    }
                };
                submenu.Items.Add(item);
            }
        }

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
}
