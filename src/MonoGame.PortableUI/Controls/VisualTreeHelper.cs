using System;
using System.Collections.Generic;
using MonoGame.PortableUI.Controls.Events;

namespace MonoGame.PortableUI.Controls
{
    public static class VisualTreeHelper
    {
        internal static List<Control> GetVisualTreeAsList(Control content, bool addTreeWhichIsGone = true)
        {
            var result = new List<Control>();
            AppendVisualTree(content, result, addTreeWhichIsGone);
            return result;
        }

        internal static void AppendVisualTree(Control content, IList<Control> result, bool addTreeWhichIsGone = true)
        {
            if (content.IsGoneShown && !addTreeWhichIsGone)
                return;

            var count = content.VisualChildCount;
            for (var i = 0; i < count; i++)
                AppendVisualTree(content.GetVisualChild(i), result, addTreeWhichIsGone);

            result.Add(content);
        }

        /// <summary>True when <paramref name="predicate"/> matches any control in the subtree
        /// (gone subtrees skipped). Allocation-free with a static lambda; stops at the first match.</summary>
        internal static bool Any<TState>(Control control, TState state, Func<Control, TState, bool> predicate)
        {
            if (control.IsGoneShown)
                return false;
            if (predicate(control, state))
                return true;

            var count = control.VisualChildCount;
            for (var i = 0; i < count; i++)
            {
                if (Any(control.GetVisualChild(i), state, predicate))
                    return true;
            }
            return false;
        }

        /// <summary>
        ///     Tunneling pre-pass for touch-down: notifies every routable control under the finger, ancestors first, and
        ///     collects them in <paramref name="previewed"/> so the screen can withdraw the preview from those that lie
        ///     under the control that takes the touch.
        /// </summary>
        internal static void PreviewTouchDown(Control control, TouchEventArgs args, List<Control>? previewed = null)
        {
            if (control.IsGone || !control.IsVisible || !control.IsEnabled || !control.IsHitTestVisible)
                return;
            var inside = control.ClippingRect.Contains(args.Position);
            // Children drawn outside a control that does not clip them are touchable there too (see IterateVisualTree).
            if (!inside && control.ClipsDescendants)
                return;

            if (inside && control.OnPreviewTouchDown(args))
                previewed?.Add(control);
            if (args.CaughtBy != null)
                return;
            var count = control.VisualChildCount;
            for (var i = 0; i < count && args.CaughtBy == null; i++)
                PreviewTouchDown(control.GetVisualChild(i), args, previewed);
        }

        /// <summary>Cancels pending touch presses in the subtree below <paramref name="control"/>.</summary>
        internal static void CancelDescendantTouches(Control control, TouchEventArgs args)
        {
            var count = control.VisualChildCount;
            for (var i = 0; i < count; i++)
            {
                var descendant = control.GetVisualChild(i);
                descendant.CancelPendingTouch(args);
                CancelDescendantTouches(descendant, args);
            }
        }

        /// <summary>Input-routing walk, topmost child first: skips subtrees that are gone, invisible, disabled or hit-test invisible.</summary>
        internal static void IterateVisualTree<T>(Control control, T args, Func<Control, T, bool> actionFunc, Action<Control, T> action, Func<Control, T, bool>? treeFunc) where T : BaseEventArgs
        {
            if (control.IsGone || !control.IsVisible || !control.IsEnabled || !control.IsHitTestVisible)
                return;
            var actionAppliesToControl = actionFunc(control, args);
            // Input reaches what is drawn: a control that does not clip its children (most panels) draws a child
            // that overflows it, so the walk must reach that child outside the control's own box too. Only
            // ClipsDescendants (scroll viewers) cuts the subtree off, as it does when drawing.
            var goIntoTree = (treeFunc?.Invoke(control, args) ?? actionAppliesToControl) || !control.ClipsDescendants;
            if (!goIntoTree)
                return;
            if (control.CapturesInputBeforeDescendants(args) && actionAppliesToControl)
            {
                action(control, args);
                if (args.Handled)
                    return;
            }
            // Children are drawn in order, so the last one is topmost: hit-test back to front so
            // an overlapping sibling on top gets the event before the one below.
            for (var i = control.VisualChildCount - 1; i >= 0; i--)
            {
                // A handler may have removed children while we were routing.
                if (i >= control.VisualChildCount)
                    continue;
                IterateVisualTree(control.GetVisualChild(i), args, actionFunc, action, treeFunc);
                if (args.Handled)
                    return;
            }
            if (actionAppliesToControl)
                action(control, args);
        }

        /// <summary>
        ///     Brings the hover of a subtree in line with the pointer: leaves what it does not reach (any more) and enters
        ///     what it reaches now.
        /// </summary>
        internal static void RefreshHover(Control control, MouseEventArgs args)
        {
            LeaveUnreached(control, args);
            EnterReached(control, args);
        }

        /// <summary>
        ///     Enters what lies under the pointer - by hover state, not by crossing an edge: a control that appeared, moved or
        ///     was enabled there, or a list row recycled there (reset, then re-used for another item), must hover even though
        ///     the pointer never crossed its edge.
        /// </summary>
        internal static void EnterReached(Control control, MouseEventArgs args)
        {
            args.Handled = false;
            IterateVisualTree(control, args,
                static (c, a) => !c.IsMouseHovering && c.ClippingRect.Contains(a.Position),
                static (c, a) => c.OnMouseEnter(a),
                static (c, a) => c.ClippingRect.Contains(a.Position));
        }

        /// <summary>
        ///     Ends the hover of every control the pointer does not reach: it is somewhere else, or the control or a parent is
        ///     hidden, disabled, not hit-test visible or clips it away there. The exact counterpart of
        ///     <see cref="EnterReached"/>, so every MouseEnter is followed by one MouseLeave. Handlers may remove children
        ///     meanwhile.
        /// </summary>
        /// <param name="control">Root of the subtree, children are left before their parents.</param>
        /// <param name="args">Where the pointer is.</param>
        /// <param name="reachable">False when the subtree does not get the pointer at all (a popup or another screen has it).</param>
        internal static void LeaveUnreached(Control control, MouseEventArgs args, bool reachable = true)
        {
            reachable = reachable && !control.IsGone && control.IsVisible && control.IsEnabled && control.IsHitTestVisible;
            var isUnderPointer = reachable && control.ClippingRect.Contains(args.Position);
            var reachesChildren = isUnderPointer || reachable && !control.ClipsDescendants;
            for (var i = control.VisualChildCount - 1; i >= 0; i--)
            {
                if (i < control.VisualChildCount)
                    LeaveUnreached(control.GetVisualChild(i), args, reachesChildren);
            }
            if (control.IsMouseHovering && !isUnderPointer)
                control.OnMouseLeave(args);
        }

    }
}
