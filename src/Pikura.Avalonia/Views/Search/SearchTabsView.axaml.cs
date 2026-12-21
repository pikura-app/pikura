using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.ViewModels;

namespace Pikura.Avalonia.Views.Search;

/// <summary>Search tab strip. Each tab keeps its own <see cref="GlobalSearchView"/>, so switching keeps its scroll and layout; only the selected one is in the visual tree.</summary>
public partial class SearchTabsView : UserControl
{
    private readonly Dictionary<SearchTab, GlobalSearchView> _views = new();
    private SearchTabsViewModel? _vm;

    public SearchTabsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= OnVmChanged;
                _vm.Tabs.CollectionChanged -= OnTabsChanged;
            }
            _vm = DataContext as SearchTabsViewModel;
            if (_vm == null) return;
            _vm.PropertyChanged += OnVmChanged;
            _vm.Tabs.CollectionChanged += OnTabsChanged;
            ShowSelected();
        };
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchTabsViewModel.SelectedTab)) ShowSelected();
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm == null) return;
        foreach (var closed in _views.Keys.Where(t => !_vm.Tabs.Contains(t)).ToList())
            _views.Remove(closed);
    }

    private void ShowSelected()
    {
        if (_vm == null) return;
        var tab = _vm.SelectedTab;
        if (!_views.TryGetValue(tab, out var view))
            _views[tab] = view = new GlobalSearchView { DataContext = tab.Vm };
        TabContent.Content = view;
    }

    private void OnTabPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: SearchTab tab } border || _vm == null) return;
        var props = e.GetCurrentPoint(border).Properties;
        e.Handled = true;
        if (props.IsMiddleButtonPressed) { _vm.CloseTab(tab); return; }
        if (props.IsLeftButtonPressed) { _vm.SelectedTab = tab; return; }
        if (!props.IsRightButtonPressed) return;

        var loc = LocalizationService.Instance;
        var menu = new ContextMenu();

        var groupMenu = new MenuItem { Header = "Add tab to group" };
        var newGroup = new MenuItem { Header = "New group" };
        newGroup.Click += (_, _) => _vm.CreateTabGroup(tab);
        groupMenu.Items.Add(newGroup);
        if (_vm.TabGroups.Count > 0)
        {
            groupMenu.Items.Add(new Separator());
            foreach (var g in _vm.TabGroups)
            {
                var grp = g;
                var mi = new MenuItem { Header = grp.Name };
                mi.Icon = new Border { Width = 10, Height = 10, CornerRadius = new global::Avalonia.CornerRadius(5), Background = grp.Brush };
                mi.Click += (_, _) => _vm.AddTabToGroup(tab, grp);
                groupMenu.Items.Add(mi);
            }
        }
        menu.Items.Add(groupMenu);
        if (tab.HasGroup)
        {
            var removeGrp = new MenuItem { Header = "Remove from group" };
            removeGrp.Click += (_, _) => _vm.RemoveTabFromGroup(tab);
            menu.Items.Add(removeGrp);
        }
        menu.Items.Add(new Separator());

        var close = new MenuItem { Header = loc["Viewer_CloseThisTab"] };
        close.Click += (_, _) => _vm.CloseTab(tab);
        menu.Items.Add(close);
        if (_vm.Tabs.Count > 1)
        {
            var others = new MenuItem { Header = loc["Viewer_CloseOtherTabs"] };
            others.Click += (_, _) => _vm.CloseOtherTabs(tab);
            menu.Items.Add(others);
        }
        if (_vm.Tabs.IndexOf(tab) < _vm.Tabs.Count - 1)
        {
            var right = new MenuItem { Header = loc["Viewer_CloseTabsToRight"] };
            right.Click += (_, _) => _vm.CloseTabsToRight(tab);
            menu.Items.Add(right);
        }
        menu.Open(border);
    }

    private void OnGroupPillPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: SearchTab { Group: { } group } } pill || _vm == null) return;
        var props = e.GetCurrentPoint(pill).Properties;
        e.Handled = true;
        if (props.IsLeftButtonPressed)
        {
            _vm.ToggleTabGroupCollapse(group);
            return;
        }
        if (!props.IsRightButtonPressed) return;

        var menu = new ContextMenu();
        var toggle = new MenuItem { Header = group.IsCollapsed ? "Expand group" : "Collapse group" };
        toggle.Click += (_, _) => _vm.ToggleTabGroupCollapse(group);
        menu.Items.Add(toggle);

        var rename = new MenuItem { Header = "Rename group..." };
        rename.Click += async (_, _) =>
        {
            var top = TopLevel.GetTopLevel(this) as Window;
            if (top == null) return;
            var name = await Views.Gallery.GalleryView.ShowGroupRenameDialogAsync(top, group.Name);
            if (!string.IsNullOrWhiteSpace(name)) _vm.RenameTabGroup(group, name);
        };
        menu.Items.Add(rename);

        var colorMenu = new MenuItem { Header = "Color" };
        foreach (var (cName, hex) in TabGroup.Palette)
        {
            var cHex = hex;
            var ci = new MenuItem { Header = cName };
            ci.Icon = new Border { Width = 10, Height = 10, CornerRadius = new global::Avalonia.CornerRadius(5), Background = global::Avalonia.Media.Brush.Parse(cHex) };
            ci.Click += (_, _) => _vm.RecolorTabGroup(group, cHex);
            colorMenu.Items.Add(ci);
        }
        menu.Items.Add(colorMenu);

        menu.Items.Add(new Separator());
        var ungroup = new MenuItem { Header = "Ungroup" };
        ungroup.Click += (_, _) => _vm.UngroupTabGroup(group);
        menu.Items.Add(ungroup);

        var closeGrp = new MenuItem { Header = "Close group" };
        closeGrp.Click += (_, _) => _vm.CloseTabGroup(group);
        menu.Items.Add(closeGrp);

        menu.Open(pill);
    }

    private void OnTabCloseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SearchTab tab }) _vm?.CloseTab(tab);
    }
}
