using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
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
        public double LastShift { get; set; }
    }

    private static readonly TimeSpan NeighborSlideDuration = TimeSpan.FromMilliseconds(140);
    private readonly List<Slot> _allSlots = new();
    private readonly List<Slot> _draggedSlots = new();
    private readonly List<Slot> _otherSlots = new();
    private readonly double _dragBlockStartX;
    private readonly double _dragBlockEndX;
    private readonly double _dragBlockWidth;
    private readonly double _stripMinX;
    private readonly double _stripMaxX;
    private readonly int _originalInsertAt;
    private int _currentInsertAt;

    public int FromIndex { get; }
    public int TargetIndex { get; private set; }
    public double StartPointerX { get; }

    private ChromeTabStripDragSession(
        Panel panel,
        Func<Control, int, bool> isDraggedPredicate,
        int fromIndex,
        double startPointerX)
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
            var slot = new Slot
            {
                CollectionIndex = i,
                Container = child,
                X = bounds.X,
                Width = bounds.Width,
                IsDragged = isDragged,
                LastShift = 0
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
        _dragBlockStartX = dragStart < double.MaxValue ? dragStart : 0;
        _dragBlockEndX = dragEnd > double.MinValue ? dragEnd : 0;
        _dragBlockWidth = dragWidth;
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
            slot.Container.Transitions = new Transitions
            {
                new TransformOperationsTransition
                {
                    Property = Visual.RenderTransformProperty,
                    Duration = NeighborSlideDuration,
                    Easing = new CubicEaseOut()
                }
            };
        }
    }

    public static ChromeTabStripDragSession? TryBegin(
        Panel panel,
        Func<Control, int, bool> isDraggedPredicate,
        int fromIndex,
        double startPointerX)
    {
        var session = new ChromeTabStripDragSession(panel, isDraggedPredicate, fromIndex, startPointerX);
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
        // _otherSlots[_originalInsertAt - 1] and _otherSlots[_originalInsertAt],
        // at dx == 0 this is mathematically guaranteed to return _originalInsertAt regardless
        // of block width (1 narrow tab or a 7-tab expanded group), and swaps past each neighbor
        // cleanly when dragged halfway across that neighbor's width.
        var probeX = _dragBlockStartX + dx;
        int insertAt = 0;
        double cursor = _stripMinX;
        for (int k = 0; k < _otherSlots.Count; k++)
        {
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
            // then slots [insertAt..end] flush to stripMaxX.
            double x = _stripMinX;
            for (int k = 0; k < _otherSlots.Count; k++)
            {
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
            }

            if (insertAt == _originalInsertAt || _otherSlots.Count == 0)
                TargetIndex = FromIndex;
            else if (insertAt < _originalInsertAt)
                TargetIndex = _otherSlots[insertAt].CollectionIndex;
            else
                TargetIndex = _otherSlots[insertAt - 1].CollectionIndex;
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
