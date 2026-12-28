using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Pikura.Avalonia.Controls;

/// <summary>How icons are drawn app-wide (Settings › Appearance › Icons).</summary>
public enum IconStyleKind { Standard, Colored, Tiles }

public static class IconStyle
{
    private static IconStyleKind _current;

    public static IconStyleKind Current
    {
        get => _current;
        set { if (_current == value) return; _current = value; Changed?.Invoke(null, EventArgs.Empty); }
    }

    public static event EventHandler? Changed;

    public static IconStyleKind Parse(string? value) =>
        Enum.TryParse<IconStyleKind>(value, true, out var k) ? k : IconStyleKind.Standard;
}

/// <summary>
/// A vector icon that follows the Icons setting: the text colour (Standard), its own colour
/// (Colored) or a coloured tile (Tiles). <see cref="Icon"/> names a geometry in Assets/Icons.axaml
/// without the "Icon" suffix; <see cref="Data"/> overrides it.
/// </summary>
public class AppIcon : Border
{
    public static readonly StyledProperty<string?> IconProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(Icon));
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<AppIcon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<string?> ToneProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(Tone));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<AppIcon, double>(nameof(Size), 16);
    /// <summary>Hidden in Standard mode (used for icons that only appear when Icons is coloured, e.g. tabs).</summary>
    public static readonly StyledProperty<bool> OptionalProperty = AvaloniaProperty.Register<AppIcon, bool>(nameof(Optional));

    public string? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public string? Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public bool Optional { get => GetValue(OptionalProperty); set => SetValue(OptionalProperty, value); }

    // Geometries drawn as lines rather than filled shapes.
    private static readonly HashSet<string> Stroked = new(StringComparer.Ordinal)
    {
        "Close", "Check", "Warning", "Image", "Paste", "Queue", "Clock", "Trash", "Fullscreen",
        "FullscreenEnter", "FullscreenExit", "Globe", "ExternalLink", "Sun", "Palette", "Panel",
        "ShowPanel", "HidePanel", "Document", "Minimize", "Maximize", "Restore", "NewTab", "Popup", "Tag",
        "Info", "Monitor", "Search",
    };

    private static readonly Dictionary<string, string> DefaultTone = new(StringComparer.Ordinal)
    {
        ["Download"] = "Green", ["Check"] = "Green", ["Plus"] = "Green", ["Play"] = "Orange",
        ["Refresh"] = "Blue", ["GridView"] = "Blue", ["ListView"] = "Blue", ["Search"] = "Sky",
        ["Close"] = "Red", ["CloseFilled"] = "Red", ["Trash"] = "Red", ["BookmarkFilled"] = "Red", ["Bookmark"] = "Red",
        ["Fullscreen"] = "Cyan", ["FullscreenEnter"] = "Cyan", ["FullscreenExit"] = "Cyan", ["NewTab"] = "Cyan", ["Popup"] = "Cyan",
        ["Star"] = "Yellow", ["New"] = "Yellow", ["Heart"] = "Pink", ["HeartFilled"] = "Pink", ["Tag"] = "Pink",
        ["Image"] = "Purple", ["Book"] = "Pink", ["Palette"] = "Purple", ["Edit"] = "Violet", ["Eye"] = "Violet", ["Document"] = "Violet",
        ["Folder"] = "Amber", ["Warning"] = "Amber", ["Clock"] = "Orange", ["Queue"] = "Orange", ["Pause"] = "Orange",
        ["Person"] = "Sky", ["Comment"] = "Sky", ["Info"] = "Sky", ["Globe"] = "Teal", ["ExternalLink"] = "Teal",
        ["Filter"] = "Indigo", ["More"] = "Slate", ["Copy"] = "Slate", ["Paste"] = "Slate", ["Panel"] = "Slate", ["ShowPanel"] = "Slate",
        ["HidePanel"] = "Slate", ["Lock"] = "Gray", ["Monitor"] = "Slate", ["Sun"] = "Amber", ["Moon"] = "Indigo",
    };

    // (on a dark surface, on a light surface)
    private static readonly Dictionary<string, (Color Dark, Color Light)> Tones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Blue"] = (Color.Parse("#60A5FA"), Color.Parse("#2563EB")),
        ["Green"] = (Color.Parse("#4ADE80"), Color.Parse("#15803D")),
        ["Red"] = (Color.Parse("#F87171"), Color.Parse("#DC2626")),
        ["Cyan"] = (Color.Parse("#22D3EE"), Color.Parse("#0E7490")),
        ["Violet"] = (Color.Parse("#A78BFA"), Color.Parse("#7C3AED")),
        ["Purple"] = (Color.Parse("#C084FC"), Color.Parse("#9333EA")),
        ["Pink"] = (Color.Parse("#F472B6"), Color.Parse("#DB2777")),
        ["Amber"] = (Color.Parse("#F59E0B"), Color.Parse("#B45309")),
        ["Yellow"] = (Color.Parse("#FACC15"), Color.Parse("#A16207")),
        ["Orange"] = (Color.Parse("#FB923C"), Color.Parse("#C2410C")),
        ["Teal"] = (Color.Parse("#2DD4BF"), Color.Parse("#0F766E")),
        ["Sky"] = (Color.Parse("#38BDF8"), Color.Parse("#0369A1")),
        ["Indigo"] = (Color.Parse("#818CF8"), Color.Parse("#4F46E5")),
        ["Slate"] = (Color.Parse("#94A3B8"), Color.Parse("#475569")),
        ["Gray"] = (Color.Parse("#A1A1AA"), Color.Parse("#52525B")),
    };

    private readonly Path _path = new()
    {
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public AppIcon()
    {
        Child = _path;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _path.StrokeLineCap = PenLineCap.Round;
        _path.StrokeJoin = PenLineJoin.Round;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        IconStyle.Changed += OnStyleChanged;
        Apply();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        IconStyle.Changed -= OnStyleChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnStyleChanged(object? sender, EventArgs e) => Apply();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IconProperty || change.Property == DataProperty || change.Property == ToneProperty
            || change.Property == SizeProperty || change.Property == OptionalProperty
            || change.Property == TextElement.ForegroundProperty || change.Property == IsEffectivelyEnabledProperty)
            Apply();
    }

    private void Apply()
    {
        var style = IconStyle.Current;
        // SetCurrentValue keeps any IsVisible binding from XAML (e.g. show/hide panel icon pairs).
        if (Optional) SetCurrentValue(IsVisibleProperty, style != IconStyleKind.Standard);

        var geometry = Data;
        if (geometry is null && Icon is { Length: > 0 } key
            && Application.Current?.TryFindResource(key + "Icon", out var res) == true)
            geometry = res as Geometry;
        _path.Data = geometry;

        var stroked = Icon is not null && Stroked.Contains(Icon);
        var fg = GetValue(TextElement.ForegroundProperty) ?? Brushes.Gray;
        var onDark = Luminance(fg) > 0.5;

        IBrush glyph;
        if (style == IconStyleKind.Standard)
        {
            glyph = fg;
            Background = null; Padding = default; CornerRadius = default;
            Width = Height = Size;
            _path.MaxWidth = _path.MaxHeight = Size;
        }
        else
        {
            var toneName = Tone ?? (Icon is not null && DefaultTone.TryGetValue(Icon, out var t) ? t : "Slate");
            var tone = Tones.TryGetValue(toneName, out var pair) ? pair : Tones["Slate"];
            var color = onDark ? tone.Dark : tone.Light;
            if (style == IconStyleKind.Colored)
            {
                glyph = new SolidColorBrush(color);
                Background = null; Padding = default; CornerRadius = default;
                Width = Height = Size;
                _path.MaxWidth = _path.MaxHeight = Size;
            }
            else
            {
                Background = new SolidColorBrush(color);
                glyph = onDark ? new SolidColorBrush(Color.Parse("#111114")) : Brushes.White;
                var box = Math.Round(Size * 1.3);
                Width = Height = box;
                CornerRadius = new CornerRadius(Math.Round(box * 0.26));
                _path.MaxWidth = _path.MaxHeight = Math.Round(Size * 0.78);
            }
        }

        if (stroked)
        {
            _path.Fill = null;
            _path.Stroke = glyph;
            _path.StrokeThickness = style == IconStyleKind.Tiles ? 1.4 : 1.6;
        }
        else
        {
            _path.Stroke = null;
            _path.Fill = glyph;
        }
        Opacity = IsEffectivelyEnabled ? 1 : 0.45;
    }

    private static double Luminance(IBrush brush) =>
        brush is ISolidColorBrush s ? (0.2126 * s.Color.R + 0.7152 * s.Color.G + 0.0722 * s.Color.B) / 255.0 : 0.8;
}

/// <summary>An <see cref="AppIcon"/> followed by a label, for button and menu content.</summary>
public class IconLabel : StackPanel
{
    public static readonly StyledProperty<string?> IconProperty = AvaloniaProperty.Register<IconLabel, string?>(nameof(Icon));
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<IconLabel, string?>(nameof(Text));
    public static readonly StyledProperty<string?> ToneProperty = AvaloniaProperty.Register<IconLabel, string?>(nameof(Tone));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<IconLabel, double>(nameof(Size), 14);
    public static readonly StyledProperty<bool> OptionalProperty = AvaloniaProperty.Register<IconLabel, bool>(nameof(Optional));

    public string? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public bool Optional { get => GetValue(OptionalProperty); set => SetValue(OptionalProperty, value); }

    private readonly AppIcon _icon = new();
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };

    public IconLabel()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 6;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_icon);
        Children.Add(_text);
        _icon[!AppIcon.IconProperty] = this[!IconProperty];
        _icon[!AppIcon.ToneProperty] = this[!ToneProperty];
        _icon[!AppIcon.SizeProperty] = this[!SizeProperty];
        _icon[!AppIcon.OptionalProperty] = this[!OptionalProperty];
        _text[!TextBlock.TextProperty] = this[!TextProperty];
    }
}
