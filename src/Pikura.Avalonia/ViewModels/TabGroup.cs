using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Pikura.Avalonia.ViewModels;

/// <summary>Chrome-style colored collapsible tab group shared across Viewer, Gallery, Pixivision, and Search tabs.</summary>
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

    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];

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

    [ObservableProperty]
    private bool _isMultiSelected;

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

    public string DisplayName
    {
        get
        {
            var label = string.IsNullOrWhiteSpace(Name) ? "Group" : Name;
            return IsCollapsed ? $"{label} ({MemberCount})" : label;
        }
    }

    /// <summary>
    /// Resolves a default name for a newly created tab group:
    /// explicit name if provided, else the single tab's title if exactly one tab was grouped,
    /// else the next unused "Group 1", "Group 2", … label.
    /// </summary>
    public static string ResolveDefaultName(
        IEnumerable<TabGroup> existingGroups,
        string? explicitName,
        string? singleTabName)
    {
        if (!string.IsNullOrWhiteSpace(explicitName))
            return explicitName.Trim();
        if (!string.IsNullOrWhiteSpace(singleTabName))
            return singleTabName.Trim();

        var used = new HashSet<string>(
            existingGroups.Select(g => g.Name?.Trim() ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);
        var n = 1;
        while (used.Contains($"Group {n}")) n++;
        return $"Group {n}";
    }

    /// <summary>
    /// Picks a random color from <see cref="Palette"/>, strongly preferring colors not yet used
    /// by <paramref name="existingGroups"/> so consecutive new groups never collide unnecessarily.
    /// </summary>
    public static string PickRandomColor(IEnumerable<TabGroup> existingGroups)
    {
        var used = new HashSet<string>(
            existingGroups.Select(g => g.ColorHex ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);
        var unused = Palette.Where(p => !used.Contains(p.Hex)).ToList();
        var pool = unused.Count > 0 ? unused : Palette.ToList();
        return pool[Random.Shared.Next(pool.Count)].Hex;
    }
}
