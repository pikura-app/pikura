using System;
using System.Collections.Generic;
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
/// - Neighboring tabs slide smoothly out of the way via a 140ms CubicEaseOut TransformOperationsTransition.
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
    private readonly List<Slot> _slots = new();
    private readonly double _dragBlockStartX;
    private readonly double _dragBlockEndX;
    private readonly double _dragBlockWidth;
    private readonly double _stripMinX;
    private readonly double _stripMaxX;
    private readonly int _firstDraggedSlotIdx;
    private readonly int _lastDraggedSlotIdx;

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
        int firstDragged = -1;
        int lastDragged = -1;

        for (int i = 0; i < panel.Children.Count; i++)
        {
            var child = panel.Children[i];
            var bounds = child.Bounds;
            if (bounds.Width <= 0) continue;

            bool isDragged = isDraggedPredicate(child, i);
            int slotIdx = _slots.Count;
            _slots.Add(new Slot
            {
                CollectionIndex = i,
                Container = child,
                X = bounds.X,
                Width = bounds.Width,
                IsDragged = isDragged,
                LastShift = 0
            });

            if (bounds.X < stripMin) stripMin = bounds.X;
            if (bounds.Right > stripMax) stripMax = bounds.Right;

            if (isDragged)
            {
                if (firstDragged < 0) firstDragged = slotIdx;
                lastDragged = slotIdx;
                if (bounds.X < dragStart) dragStart = bounds.X;
                if (bounds.Right > dragEnd) dragEnd = bounds.Right;
                dragWidth += bounds.Width;
            }
        }

        _firstDraggedSlotIdx = firstDragged;
        _lastDraggedSlotIdx = lastDragged;
        _dragBlockStartX = dragStart < double.MaxValue ? dragStart : 0;
        _dragBlockEndX = dragEnd > double.MinValue ? dragEnd : 0;
        _dragBlockWidth = dragWidth;
        _stripMinX = stripMin < double.MaxValue ? stripMin : 0;
        _stripMaxX = stripMax > double.MinValue ? stripMax : 0;

        // Configure GPU transforms: dragged containers track 1:1 (no transition lag);
        // neighbors glide out of the way with Chrome's 140ms CubicEaseOut slide.
        foreach (var slot in _slots)
        {
            if (slot.IsDragged)
            {
                slot.Container.ZIndex = 100;
                slot.Container.Transitions = null;
                slot.Container.Opacity = 0.96;
            }
            else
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
    }

    public static ChromeTabStripDragSession? TryBegin(
        Panel panel,
        Func<Control, int, bool> isDraggedPredicate,
        int fromIndex,
        double startPointerX)
    {
        var session = new ChromeTabStripDragSession(panel, isDraggedPredicate, fromIndex, startPointerX);
        return session._firstDraggedSlotIdx >= 0 && session._dragBlockWidth > 0 ? session : null;
    }

    public void Update(double pointerX)
    {
        if (_firstDraggedSlotIdx < 0 || _dragBlockWidth <= 0) return;

        var rawDx = pointerX - StartPointerX;
        var minDx = _stripMinX - _dragBlockStartX;
        var maxDx = _stripMaxX - _dragBlockEndX;
        var dx = Math.Clamp(rawDx, minDx, maxDx);

        var draggedTransform = new TranslateTransform(dx, 0);
        for (int s = _firstDraggedSlotIdx; s <= _lastDraggedSlotIdx; s++)
            _slots[s].Container.RenderTransform = draggedTransform;

        var dragLeft = _dragBlockStartX + dx;
        var dragRight = _dragBlockEndX + dx;
        int targetIndex = FromIndex;

        for (int s = 0; s < _slots.Count; s++)
        {
            var slot = _slots[s];
            if (slot.IsDragged) continue;

            double shift = 0;

            if (s < _firstDraggedSlotIdx && dragLeft < slot.X + (slot.Width * 0.45))
            {
                shift = _dragBlockWidth;
                if (targetIndex == FromIndex || slot.CollectionIndex < targetIndex)
                    targetIndex = slot.CollectionIndex;
            }
            else if (s > _lastDraggedSlotIdx && dragRight > slot.X + (slot.Width * 0.55))
            {
                shift = -_dragBlockWidth;
                if (targetIndex == FromIndex || slot.CollectionIndex > targetIndex)
                    targetIndex = slot.CollectionIndex;
            }

            if (Math.Abs(shift - slot.LastShift) > 0.01)
            {
                slot.LastShift = shift;
                slot.Container.RenderTransform = shift == 0
                    ? TransformOperations.Identity
                    : TransformOperations.Parse($"translate({shift.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px, 0px)");
            }
        }

        TargetIndex = targetIndex;
    }

    public void ClearVisuals()
    {
        foreach (var slot in _slots)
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
