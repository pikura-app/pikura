using System;
using System.ComponentModel;
using Pikura.Avalonia.ViewModels;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.Services;

/// <summary>
/// Persists the user's last side-panel preference for startup restore while keeping each
/// workspace section's Show/Hide Panel toggle independent (essential for Workspace Tabs and
/// Split View).
/// </summary>
public static class SidePanelSync
{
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
        vm.PropertyChanged += OnVm;
        return new Detach(() => vm.PropertyChanged -= OnVm);
    }

    private static void Report(bool open)
    {
        if (!HasTabs || open == IsOpen) return;
        Settings.Update(s => s.ViewerBrowsePanelHidden = !open);
    }

    private sealed class Detach(Action a) : IDisposable
    {
        private Action? _a = a;
        public void Dispose() { _a?.Invoke(); _a = null; }
    }
}
