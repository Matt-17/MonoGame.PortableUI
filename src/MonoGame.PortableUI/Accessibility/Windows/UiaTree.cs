#if !ANDROID
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using MonoGame.PortableUI.Common;
using MonoGame.PortableUI.Controls;

namespace MonoGame.PortableUI.Accessibility.Windows
{
    /// <summary>
    ///     The published state the providers answer from. The game thread writes it, UI Automation reads it on its own
    ///     threads, so everything in here is replaced as a whole and never changed.
    /// </summary>
    internal sealed class UiaTree
    {
        private static readonly TimeSpan FirstTreeTimeout = TimeSpan.FromMilliseconds(500);

        private readonly ScreenEngine _engine;
        private readonly Func<WindowPlacement> _placement;
        private readonly Func<nint> _host;
        private readonly ConcurrentDictionary<int, UiaNode> _providers = new ConcurrentDictionary<int, UiaNode>();
        private readonly ManualResetEventSlim _published = new ManualResetEventSlim();
        private volatile Snapshot _snapshot = new Snapshot(Array.Empty<AccessibilityNode>());
        private volatile View _view = new View(1, 0, 0);
        private volatile int _gameThread = Environment.CurrentManagedThreadId;
        private volatile bool _windowHasFocus;

        /// <param name="engine">Runs the actions.</param>
        /// <param name="placement">Where the window is now; called on UI Automation's threads.</param>
        /// <param name="host">The window's own provider with a reference for the caller, or zero.</param>
        public UiaTree(ScreenEngine engine, Func<WindowPlacement> placement, Func<nint> host)
        {
            _engine = engine;
            _placement = placement;
            _host = host;
            Root = new UiaRoot(this);
        }

        public UiaRoot Root { get; }

        public bool WindowHasFocus
        {
            get => _windowHasFocus;
            set => _windowHasFocus = value;
        }

        public Snapshot Current => _snapshot;

        /// <summary>Takes over a new tree and returns the one before (game thread).</summary>
        public Snapshot Publish(IReadOnlyList<AccessibilityNode> nodes)
        {
            var previous = _snapshot;
            var next = new Snapshot(nodes);
            FollowView();
            _snapshot = next;
            _published.Set();
            foreach (var id in _providers.Keys)
            {
                if (next.Find(id) == null)
                    _providers.TryRemove(id, out _);
            }
            return previous;
        }

        /// <summary>Takes over the scale and letter-box offset, which change without a new tree (game thread).</summary>
        public void FollowView()
        {
            _gameThread = Environment.CurrentManagedThreadId;
            var unit = _engine.LayoutToWindow(new Rect(0, 0, 1, 1));
            var view = _view;
            if (view.Scale != unit.Width || view.Left != unit.Left || view.Top != unit.Top)
                _view = new View(unit.Width, unit.Left, unit.Top);
        }

        /// <summary>
        ///     The tree for a reader that starts at the window. Its first question is what switches the tree on, so that
        ///     one waits for the next update instead of finding an empty window.
        /// </summary>
        public Snapshot Enter()
        {
            if (!_published.IsSet && Environment.CurrentManagedThreadId != _gameThread)
            {
                _published.Wait(FirstTreeTimeout);
                _published.Set(); // wait once; a game that does not update stays empty
            }
            return _snapshot;
        }

        public UiaNode Provider(AccessibilityNode node) => _providers.GetOrAdd(node.Id, static (id, tree) => new UiaNode(tree, id), this);

        public nint CreateHostProvider() => _host();

        public UiaRect ClientBounds()
        {
            var window = _placement();
            return new UiaRect { Left = window.Left, Top = window.Top, Width = window.Width, Height = window.Height };
        }

        /// <summary>Layout units to screen pixels.</summary>
        public UiaRect ToScreen(Rect bounds)
        {
            var view = _view;
            var window = _placement();
            return new UiaRect
            {
                Left = window.Left + (bounds.Left * view.Scale + view.Left) * window.ScaleX,
                Top = window.Top + (bounds.Top * view.Scale + view.Top) * window.ScaleY,
                Width = bounds.Width * view.Scale * window.ScaleX,
                Height = bounds.Height * view.Scale * window.ScaleY
            };
        }

        /// <summary>The smallest visible node under a screen position.</summary>
        public AccessibilityNode? HitTest(double x, double y)
        {
            var view = _view;
            var window = _placement();
            var point = new PointF(
                (float)(((x - window.Left) / window.ScaleX - view.Left) / view.Scale),
                (float)(((y - window.Top) / window.ScaleY - view.Top) / view.Scale));
            AccessibilityNode? best = null;
            foreach (var node in Enter().Nodes)
            {
                if (node.IsOffscreen || !node.Bounds.Contains(point))
                    continue;
                if (best == null || node.Bounds.Width * node.Bounds.Height <= best.Bounds.Width * best.Bounds.Height)
                    best = node;
            }
            return best;
        }

        /// <summary>Does something with the control on the game thread, unless it is gone or covered by then.</summary>
        public void Run(AccessibilityNode node, Action<Control> action)
        {
            var control = node.Control;
            _engine.InvokeOnGameThread(() =>
            {
                if (control.Screen is not { } screen || !ReferenceEquals(screen, _engine.ActiveScreen))
                    return;
                // A reader works like the keyboard: the focus ring shows, menus and dialogs take the focus.
                _engine.KeyboardNavigationActive = true;
                action(control);
            });
        }

        internal sealed class Snapshot
        {
            private readonly Dictionary<int, int> _positions;

            public Snapshot(IReadOnlyList<AccessibilityNode> nodes)
            {
                Nodes = nodes;
                _positions = new Dictionary<int, int>(nodes.Count);
                for (var i = 0; i < nodes.Count; i++)
                {
                    _positions[nodes[i].Id] = i;
                    if (Focused == null && nodes[i].Has(AccessibilityStates.Focused))
                        Focused = nodes[i].Role == AccessibilityRole.List ? SelectedItem(nodes, i) ?? nodes[i] : nodes[i];
                }
            }

            private static AccessibilityNode? SelectedItem(IReadOnlyList<AccessibilityNode> nodes, int list)
            {
                for (var i = list + 1; i < nodes.Count && nodes[i].Role == AccessibilityRole.ListItem; i++)
                {
                    if (nodes[i].Has(AccessibilityStates.Selected))
                        return nodes[i];
                }
                return null;
            }

            public IReadOnlyList<AccessibilityNode> Nodes { get; }

            /// <summary>The focused node. A list keeps the focus while the arrow keys move its selection; readers follow
            /// the focus, so there it is the selected row.</summary>
            public AccessibilityNode? Focused { get; }

            public AccessibilityNode? Find(int id) => _positions.TryGetValue(id, out var index) ? Nodes[index] : null;

            /// <summary>The node <paramref name="offset"/> places after the one with this id.</summary>
            public AccessibilityNode? Neighbour(int id, int offset)
                => _positions.TryGetValue(id, out var index) && index + offset >= 0 && index + offset < Nodes.Count ? Nodes[index + offset] : null;

            public bool HasSameOrder(Snapshot other)
            {
                if (Nodes.Count != other.Nodes.Count)
                    return false;
                for (var i = 0; i < Nodes.Count; i++)
                {
                    if (Nodes[i].Id != other.Nodes[i].Id)
                        return false;
                }
                return true;
            }
        }

        private sealed class View
        {
            public View(float scale, float left, float top)
            {
                Scale = scale;
                Left = left;
                Top = top;
            }

            public float Scale { get; }
            public float Left { get; }
            public float Top { get; }
        }
    }
}
#endif
