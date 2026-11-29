using System;
using System.ComponentModel;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.Services;

/// <summary>
/// One open/closed state for the artwork side panel, shared by every screen that hosts it.
/// Hiding the panel on Rankings hides it on Gallery, Search and the rest, and switching screens
/// no longer reopens it. Changes made while no artwork tabs are open (the panel closing because
/// the last tab closed) are not treated as a choice.
/// </summary>
public static class SidePanelSync
{
    private static event Action<bool>? Changed;

    private static SettingsService Settings => AppServices.Get<SettingsService>();
    private static bool HasTabs
    {
        get { try { return AppServices.Get<GalleryViewModel>().HasTabs; } catch { return false; } }
    }

    /// <summary>The panel state the user last chose.</summary>
    public static bool IsOpen => !Settings.Current.ViewerBrowsePanelHidden;

    public static IDisposable Attach(INotifyPropertyChanged vm, Func<bool> get, Action<bool> set)
    {
        void OnVm(object? _, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "ShowPreview") Report(get());
        }
        void OnShared(bool open)
        {
            if (HasTabs && get() != open) set(open);
        }
        vm.PropertyChanged += OnVm;
        Changed += OnShared;
        return new Detach(() => { vm.PropertyChanged -= OnVm; Changed -= OnShared; });
    }

    private static void Report(bool open)
    {
        if (!HasTabs || open == IsOpen) return;
        Settings.Update(s => s.ViewerBrowsePanelHidden = !open);
        Changed?.Invoke(open);
    }

    private sealed class Detach(Action a) : IDisposable
    {
        private Action? _a = a;
        public void Dispose() { _a?.Invoke(); _a = null; }
    }
}
