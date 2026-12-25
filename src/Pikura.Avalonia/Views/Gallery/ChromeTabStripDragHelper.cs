using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace Pikura.Avalonia.Views.Gallery;

/// <summary>
/// Chrome-style 60fps GPU-only tab &amp; tab-group drag engine.
/// Keeps the underlying collection untouched while dragging:
/// - The dragged tab (or whole group block) tracks the cursor 1:1 with zero layout churn.
/// - All non-dragged tabs are packed contiguously around a single insertion index `insertAt`,
///   sliding smoothly via a 140ms CubicEaseOut TransformOperationsTransition — making gaps
///   or neighbor overlaps mathematically impossible even with variable-width tabs.
/// - For single-tab drags, any visible expanded group pill on the first tab of a group is
///   counter-transformed so the colored group pill stays pinned in place while tabs slide
///   smoothly into or out of the first slot (matching Chrome's tab group behavior).
/// - A single ViewModel Move() commits the final order on drop.
/// </summary>
internal sealed class ChromeTabStripDragSession
{
    private sealed class Slot
    {
        public required int CollectionIndex { get; init; }
        public required Control Container { get; init; }
        public required double X { get; init; }
        public required double Width { get; init; }
        public required bool IsDragged { get; init; }
        public Control? Pill { get; init; }
        public double PillWidth { get; init; }
        public double LastShift { get; set; }
        public double LastPillShift { get; set; }
    }

    private static readonly TimeSpan NeighborSlideDuration = TimeSpan.FromMilliseconds(140);
    private readonly List<Slot> _allSlots = new();
    private readonly List<Slot> _draggedSlots = new();
    private readonly List<Slot> _otherSlots = new();
    private readonly double _dragBlockStartX;
    private readonly double _dragBlockEndX;
    private readonly double _dragBlockWidth;
    private readonly Control? _draggedPill;
    private readonly double _draggedPillWidth;
    private readonly double _stripMinX;
    private readonly double _stripMaxX;
    private readonly int _originalInsertAt;
    private int _currentInsertAt;

    public int FromIndex { get; }
    public int TargetIndex { get; private set; }
    public double StartPointerX { get; }

    private static (Control? Pill, double Width) FindVisibleExpandedGroupPill(Control container)
    {
        if (container is ContentPresenter { Child: StackPanel { Children.Count: >= 2 } sp }
            && sp.Children[0] is Border { Name: "ArtistGroupPill" or "GroupPill", IsVisible: true } pill
            && pill.Bounds.Width > 0
            && sp.Children[1] is Control tab
            && tab.IsVisible
            && tab.Bounds.Width > 0)
        {
            return (pill, pill.Bounds.Width + pill.Margin.Left + pill.Margin.Right);
        }
        return (null, 0);
    }

    private static Transitions CreateSlideTransitions() => new()
    {
        new TransformOperationsTransition
        {
            Property = Visual.RenderTransformProperty,
            Duration = NeighborSlideDuration,
            Easing = new CubicEaseOut()
        }
    };

    private ChromeTabStripDragSession(
        Panel panel,
        Func<Control, int, bool> isDraggedPredicate,
        int fromIndex,
        double startPointerX,
        bool isGroupDrag)
    {
        FromIndex = fromIndex;
        TargetIndex = fromIndex;
        StartPointerX = startPointerX;

        double dragStart = double.MaxValue;
        double dragEnd = double.MinValue;
        double dragWidth = 0;
        double stripMin = double.MaxValue;
        double stripMax = double.MinValue;
        int originalInsertAt = 0;
        bool seenDragged = false;

        for (int i = 0; i < panel.Children.Count; i++)
        {
            var child = panel.Children[i];
            var bounds = child.Bounds;
            if (bounds.Width <= 0) continue;

            bool isDragged = isDraggedPredicate(child, i);
            var (pill, pillWidth) = isGroupDrag ? (null, 0.0) : FindVisibleExpandedGroupPill(child);
            var slot = new Slot
            {
                CollectionIndex = i,
                Container = child,
                X = bounds.X,
                Width = bounds.Width,
                IsDragged = isDragged,
                Pill = pill,
                PillWidth = pillWidth,
                LastShift = 0,
                LastPillShift = 0
            };
            _allSlots.Add(slot);

            if (bounds.X < stripMin) stripMin = bounds.X;
            if (bounds.Right > stripMax) stripMax = bounds.Right;

            if (isDragged)
            {
                seenDragged = true;
                _draggedSlots.Add(slot);
                if (bounds.X < dragStart) dragStart = bounds.X;
                if (bounds.Right > dragEnd) dragEnd = bounds.Right;
                dragWidth += bounds.Width;
            }
            else
            {
                if (!seenDragged) originalInsertAt++;
                _otherSlots.Add(slot);
            }
        }

        _originalInsertAt = originalInsertAt;
        _currentInsertAt = originalInsertAt;

        // If dragging a single tab that happens to be the first tab of an expanded group,
        // keep its group pill pinned in place and treat only the tab body as the movable block.
        if (!isGroupDrag && _draggedSlots.Count == 1 && _draggedSlots[0].Pill is { } draggedPill && _draggedSlots[0].PillWidth > 0)
        {
            _draggedPill = draggedPill;
            _draggedPillWidth = _draggedSlots[0].PillWidth;
            _dragBlockStartX = _draggedSlots[0].X + _draggedPillWidth;
            _dragBlockEndX = _draggedSlots[0].X + _draggedSlots[0].Width;
            _dragBlockWidth = Math.Max(1.0, _draggedSlots[0].Width - _draggedPillWidth);
            _draggedPill.Transitions = null;
            _draggedPill.RenderTransform = TransformOperations.Identity;
        }
        else
        {
            _dragBlockStartX = dragStart < double.MaxValue ? dragStart : 0;
            _dragBlockEndX = dragEnd > double.MinValue ? dragEnd : 0;
            _dragBlockWidth = dragWidth;
        }

        _stripMinX = stripMin < double.MaxValue ? stripMin : 0;
        _stripMaxX = stripMax > double.MinValue ? stripMax : 0;

        foreach (var slot in _draggedSlots)
        {
            slot.Container.ZIndex = 100;
            slot.Container.Transitions = null;
            slot.Container.Opacity = 0.96;
        }

        foreach (var slot in _otherSlots)
        {
            slot.Container.ZIndex = 0;
            slot.Container.RenderTransform = TransformOperations.Identity;
            slot.Container.Transitions = CreateSlideTransitions();
            if (slot.Pill != null)
            {
                slot.Pill.RenderTransform = TransformOperations.Identity;
                slot.Pill.Transitions = CreateSlideTransitions();
            }
        }
    }

    public static ChromeTabStripDragSession? TryBegin(
        Panel panel,
        Func<Control, int, bool> isDraggedPredicate,
        int fromIndex,
        double startPointerX,
        bool isGroupDrag = false)
    {
        var session = new ChromeTabStripDragSession(panel, isDraggedPredicate, fromIndex, startPointerX, isGroupDrag);
        return session._draggedSlots.Count > 0 && session._dragBlockWidth > 0 ? session : null;
    }

    /// <summary>
    /// Pure helper: given the widths of all non-dragged visible tabs, the strip start X,
    /// and the dragged block's current center X, computes the unique contiguous insertion index
    /// (0 .. otherWidths.Count). Guaranteed monotonic with zero gaps or overlaps.
    /// </summary>
    internal static int ComputeInsertIndex(IReadOnlyList<double> otherWidths, double stripMinX, double dragCenterX)
    {
        double cursor = stripMinX;
        for (int k = 0; k < otherWidths.Count; k++)
        {
            double w = otherWidths[k];
            if (dragCenterX < cursor + (w * 0.5))
                return k;
            cursor += w;
        }
        return otherWidths.Count;
    }

    /// <summary>
    /// Pure helper: maps the contiguous insertion index back to the target collection index
    /// expected by MoveArtistTab / MoveViewerTab / Move*TabGroup.
    /// </summary>
    internal static int ComputeTargetCollectionIndex(
        IReadOnlyList<int> otherCollectionIndices,
        int originalInsertAt,
        int insertAt,
        int fromIndex)
    {
        if (insertAt == originalInsertAt || otherCollectionIndices.Count == 0)
            return fromIndex;
        if (insertAt < originalInsertAt)
            return otherCollectionIndices[insertAt];
        return otherCollectionIndices[insertAt - 1];
    }

    public void Update(double pointerX)
    {
        if (_draggedSlots.Count == 0 || _dragBlockWidth <= 0) return;

        var rawDx = pointerX - StartPointerX;
        var minDx = _stripMinX - _dragBlockStartX;
        var maxDx = _stripMaxX - _dragBlockEndX;
        var dx = Math.Clamp(rawDx, minDx, maxDx);

        var draggedTransform = new TranslateTransform(dx, 0);
        for (int i = 0; i < _draggedSlots.Count; i++)
            _draggedSlots[i].Container.RenderTransform = draggedTransform;

        // Compute the single contiguous insertion slot using the dragged block's leading edge.
        // Because _dragBlockStartX sits exactly at the packed boundary between
        // _otherSlots[_originalInsertAt - 1] and _otherSlots[_originalInsertAt] (accounting for
        // any pinned group pill on the dragged first tab), at dx == 0 this is mathematically
        // guaranteed to return _originalInsertAt regardless of block width, and swaps past each
        // neighbor cleanly when dragged halfway across that neighbor's width.
        var probeX = _dragBlockStartX + dx;
        int insertAt = 0;
        double cursor = _stripMinX;
        for (int k = 0; k < _otherSlots.Count; k++)
        {
            if (_draggedPillWidth > 0 && k == _originalInsertAt)
                cursor += _draggedPillWidth;
            var w = _otherSlots[k].Width;
            if (probeX < cursor + (w * 0.5))
                break;
            cursor += w;
            insertAt = k + 1;
        }

        if (insertAt != _currentInsertAt)
        {
            _currentInsertAt = insertAt;

            // Pack every non-dragged tab contiguously around [insertAt]:
            // slots [0..insertAt-1] flush from stripMinX, then a gap of _dragBlockWidth,
            // then slots [insertAt..end] flush to stripMaxX (reserving _draggedPillWidth at
            // _originalInsertAt when the dragged tab's group pill stays pinned in place).
            double x = _stripMinX;
            for (int k = 0; k < _otherSlots.Count; k++)
            {
                if (_draggedPillWidth > 0 && k == _originalInsertAt) x += _draggedPillWidth;
                if (k == insertAt) x += _dragBlockWidth;
                var slot = _otherSlots[k];
                var shift = x - slot.X;
                x += slot.Width;

                if (Math.Abs(shift - slot.LastShift) > 0.01)
                {
                    slot.LastShift = shift;
                    slot.Container.RenderTransform = Math.Abs(shift) < 0.01
                        ? TransformOperations.Identity
                        : TransformOperations.Parse($"translate({shift.ToString("0.##", CultureInfo.InvariantCulture)}px, 0px)");
                }

                // If another tab is dragged into the first slot of an expanded group, counter-shift
                // the group pill so the colored pill stays pinned at the left edge of the group
                // while the first tab glides smoothly to the right.
                if (slot.Pill != null)
                {
                    double pillShift = (k == insertAt && shift > 0.01) ? -shift : 0.0;
                    if (Math.Abs(pillShift - slot.LastPillShift) > 0.01)
                    {
                        slot.LastPillShift = pillShift;
                        slot.Pill.RenderTransform = Math.Abs(pillShift) < 0.01
                            ? TransformOperations.Identity
                            : TransformOperations.Parse($"translate({pillShift.ToString("0.##", CultureInfo.InvariantCulture)}px, 0px)");
                    }
                }
            }

            if (insertAt == _originalInsertAt || _otherSlots.Count == 0)
                TargetIndex = FromIndex;
            else if (insertAt < _originalInsertAt)
                TargetIndex = _otherSlots[insertAt].CollectionIndex;
            else
                TargetIndex = _otherSlots[insertAt - 1].CollectionIndex;
        }

        // Keep the pinned group pill stationary when dragging the first tab of an expanded group.
        if (_draggedPill != null)
        {
            double desiredPillOffset = _currentInsertAt < _originalInsertAt ? _dragBlockWidth : 0.0;
            _draggedPill.RenderTransform = new TranslateTransform(desiredPillOffset - dx, 0);
        }
    }

    public void ClearVisuals()
    {
        foreach (var slot in _allSlots)
        {
            slot.Container.Transitions = null;
            slot.Container.RenderTransform = null;
            slot.Container.ZIndex = 0;
            slot.Container.Opacity = 1.0;
            if (slot.Pill != null)
            {
                slot.Pill.Transitions = null;
                slot.Pill.RenderTransform = null;
            }
        }
    }

    public static void AutoScrollEdge(ScrollViewer? scroll, PointerEventArgs e)
    {
        if (scroll == null || scroll.Bounds.Width <= 0) return;
        var viewX = e.GetPosition(scroll).X;
        const double edgeZone = 36.0;
        const double step = 14.0;
        if (viewX < edgeZone && scroll.Offset.X > 0)
            scroll.Offset = new Vector(Math.Max(0, scroll.Offset.X - step), scroll.Offset.Y);
        else if (viewX > scroll.Bounds.Width - edgeZone)
            scroll.Offset = new Vector(scroll.Offset.X + step, scroll.Offset.Y);
    }
}
