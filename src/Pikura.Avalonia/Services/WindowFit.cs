using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Pikura.Avalonia.Services;

/// <summary>
/// Keeps every window inside the screen it opens on. Fixed-size dialogs (Quick Setup, Changelog,
/// the viewer window) would otherwise run off small or highly scaled displays, e.g. 1366×768 at 125%.
/// </summary>
public static class WindowFit
{
    public static void Register() =>
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => Fit(w), RoutingStrategies.Direct);

    public static void Fit(Window w)
    {
        if (w.WindowState != WindowState.Normal) return;
        var screen = w.Screens.ScreenFromWindow(w) ?? w.Screens.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        var scaling = screen.Scaling;
        var maxW = Math.Floor(area.Width / scaling);
        var maxH = Math.Floor(area.Height / scaling);
        var resized = false;

        if (w.MinWidth > maxW) w.MinWidth = maxW;
        if (w.MinHeight > maxH) w.MinHeight = maxH;
        if (w.Bounds.Width > maxW) { w.Width = maxW; resized = true; }
        if (w.Bounds.Height > maxH) { w.Height = maxH; resized = true; }

        var pxW = (int)(Math.Min(w.Bounds.Width, maxW) * scaling);
        var pxH = (int)(Math.Min(w.Bounds.Height, maxH) * scaling);
        var p = w.Position;
        var x = Math.Clamp(p.X, area.X, Math.Max(area.X, area.Right - pxW));
        var y = Math.Clamp(p.Y, area.Y, Math.Max(area.Y, area.Bottom - pxH));
        if (resized && w.WindowStartupLocation != WindowStartupLocation.Manual)
        {
            x = area.X + Math.Max(0, (area.Width - pxW) / 2);
            y = area.Y + Math.Max(0, (area.Height - pxH) / 2);
        }
        if (x != p.X || y != p.Y) w.Position = new PixelPoint(x, y);
    }
}
