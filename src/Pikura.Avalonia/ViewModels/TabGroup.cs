using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Pikura.Avalonia.ViewModels;

/// <summary>Chrome-style colored collapsible tab group shared by Gallery artist tabs and Pixivision article tabs.</summary>
public partial class TabGroup : ObservableObject
{
    public static readonly (string Name, string Hex)[] Palette =
    [
        ("Blue",   "#4C8BF5"),
        ("Purple", "#A855F7"),
        ("Pink",   "#EC4899"),
        ("Red",    "#EF4444"),
        ("Orange", "#F97316"),
        ("Yellow", "#EAB308"),
        ("Green",  "#22C55E"),
        ("Cyan",   "#06B6D4"),
    ];

    public string Id { get; init; } = System.Guid.NewGuid().ToString("N")[..8];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string _name = "Group";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Brush))]
    private string _colorHex = Palette[0].Hex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private bool _isCollapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private int _memberCount;

    private IBrush? _cachedBrush;
    private string? _cachedBrushHex;

    public IBrush Brush
    {
        get
        {
            if (_cachedBrush != null && _cachedBrushHex == ColorHex) return _cachedBrush;
            try { _cachedBrush = global::Avalonia.Media.Brush.Parse(ColorHex); }
            catch { _cachedBrush = Brushes.CornflowerBlue; }
            _cachedBrushHex = ColorHex;
            return _cachedBrush;
        }
    }

    public string DisplayName => IsCollapsed ? $"{Name} ({MemberCount})" : Name;
}
