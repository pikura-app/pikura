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

    private void OnTabCloseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SearchTab tab }) _vm?.CloseTab(tab);
    }
}
