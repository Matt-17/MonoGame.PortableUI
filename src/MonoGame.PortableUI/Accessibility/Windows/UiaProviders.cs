#if !ANDROID
using System;
using System.Runtime.InteropServices.Marshalling;
using MonoGame.PortableUI.Controls;

namespace MonoGame.PortableUI.Accessibility.Windows
{
    /// <summary>The window: every exposed control is its child, in reading order.</summary>
    [GeneratedComClass]
    internal sealed partial class UiaRoot : IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot
    {
        public const string FrameworkId = "PortableUI";

        private readonly UiaTree _tree;

        public UiaRoot(UiaTree tree)
        {
            _tree = tree;
        }

        public int GetProviderOptions() => Uia.ServerSideProvider;

        public nint GetPatternProvider(int patternId) => 0;

        // Name, type and the rest come from the window itself (the host provider).
        public UiaVariant GetPropertyValue(int propertyId) => propertyId == Uia.FrameworkIdProperty ? UiaVariant.From(FrameworkId) : default;

        public nint GetHostRawElementProvider() => _tree.CreateHostProvider();

        public IRawElementProviderFragment? Navigate(int direction)
        {
            if (direction is not (Uia.NavigateFirstChild or Uia.NavigateLastChild))
                return null; // what is beside and above the window is the host provider's business
            var nodes = _tree.Enter().Nodes;
            return nodes.Count == 0 ? null : _tree.Provider(nodes[direction == Uia.NavigateFirstChild ? 0 : nodes.Count - 1]);
        }

        public nint GetRuntimeId() => 0; // the window's

        public UiaRect GetBoundingRectangle() => default; // the window's

        public nint GetEmbeddedFragmentRoots() => 0;

        public void SetFocus()
        {
        }

        public IRawElementProviderFragmentRoot GetFragmentRoot() => this;

        public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y)
            => _tree.HitTest(x, y) is { } node ? _tree.Provider(node) : this;

        public IRawElementProviderFragment? GetFocus() => _tree.Enter().Focused is { } node ? _tree.Provider(node) : null;
    }

    /// <summary>One control. Keeps only the id and looks the node up in the current tree for every answer.</summary>
    [GeneratedComClass]
    internal sealed partial class UiaNode : IRawElementProviderSimple, IRawElementProviderFragment, IInvokeProvider, IToggleProvider,
        ISelectionItemProvider, IRangeValueProvider, IValueProvider, IExpandCollapseProvider, IScrollItemProvider
    {
        private readonly UiaTree _tree;
        private readonly int _id;

        public UiaNode(UiaTree tree, int id)
        {
            _tree = tree;
            _id = id;
        }

        private AccessibilityNode Node => _tree.Current.Find(_id) ?? throw Uia.ElementNotAvailable();

        private AccessibilityNode EnabledNode
        {
            get
            {
                var node = Node;
                return node.Has(AccessibilityStates.Disabled) ? throw Uia.ElementNotEnabled() : node;
            }
        }

        private AccessibilityRange Range => Node.Range ?? throw new InvalidOperationException();

        public int GetProviderOptions() => Uia.ServerSideProvider;

        public unsafe nint GetPatternProvider(int patternId)
            => UiaMapping.Supports(Node, patternId) ? (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(this) : 0;

        public UiaVariant GetPropertyValue(int propertyId) => UiaMapping.Property(Node, propertyId, _tree.WindowHasFocus && _tree.Current.Focused?.Id == _id);

        public nint GetHostRawElementProvider() => 0;

        public IRawElementProviderFragment? Navigate(int direction)
        {
            switch (direction)
            {
                case Uia.NavigateParent:
                    return _tree.Root;
                case Uia.NavigateNextSibling:
                    return _tree.Current.Neighbour(_id, 1) is { } next ? _tree.Provider(next) : null;
                case Uia.NavigatePreviousSibling:
                    return _tree.Current.Neighbour(_id, -1) is { } previous ? _tree.Provider(previous) : null;
                default:
                    return null;
            }
        }

        public nint GetRuntimeId() => NativeMethods.CreateIntArray(Uia.AppendRuntimeId, _id);

        public UiaRect GetBoundingRectangle() => _tree.ToScreen(Node.Bounds);

        public nint GetEmbeddedFragmentRoots() => 0;

        public IRawElementProviderFragmentRoot GetFragmentRoot() => _tree.Root;

        public void SetFocus()
        {
            var node = EnabledNode;
            if ((node.Actions & AccessibilityActions.Focus) == 0)
                throw new InvalidOperationException();
            _tree.Run(node, static control =>
            {
                if (AccessibilityTree.PerformAction(control, AccessibilityActions.Focus))
                    Screen.BringIntoView(control);
            });
        }

        // The patterns. Actions return at once, the control follows in the next update.

        private void Activate() => _tree.Run(EnabledNode, static control => AccessibilityTree.PerformAction(control, AccessibilityActions.Activate));

        public void Invoke() => Activate();

        public void Toggle() => Activate();

        public int GetToggleState() => UiaMapping.ToggleState(Node);

        public void Select()
        {
            if (!UiaMapping.IsSelected(EnabledNode))
                Activate();
        }

        public void AddToSelection() => Select();

        public void RemoveFromSelection()
        {
            // Lists, tabs and radio buttons keep one selected; where several can be, activating the item takes it out.
            if (UiaMapping.IsSelected(EnabledNode))
                throw new InvalidOperationException();
        }

        public bool GetIsSelected() => UiaMapping.IsSelected(Node);

        public nint GetSelectionContainer() => 0;

        void IRangeValueProvider.SetValue(double value)
        {
            var node = EnabledNode;
            if (node.Role != AccessibilityRole.Slider || node.Range is not { } range)
                throw new InvalidOperationException();
            if (!(value >= range.Minimum && value <= range.Maximum))
                throw new ArgumentException(null, nameof(value));
            _tree.Run(node, control => AccessibilityTree.SetValue(control, (float)value));
        }

        double IRangeValueProvider.GetValue() => Range.Value;

        bool IRangeValueProvider.GetIsReadOnly() => Node.Role != AccessibilityRole.Slider || Node.Has(AccessibilityStates.Disabled);

        public double GetMaximum() => Range.Maximum;

        public double GetMinimum() => Range.Minimum;

        public double GetLargeChange() => Range.LargeChange;

        public double GetSmallChange() => Range.SmallChange;

        void IValueProvider.SetValue(string? value)
        {
            var node = EnabledNode;
            if (!AcceptsText(node))
                throw new InvalidOperationException();
            _tree.Run(node, control => AccessibilityTree.SetValue(control, value ?? ""));
        }

        string IValueProvider.GetValue() => Node.Value ?? "";

        bool IValueProvider.GetIsReadOnly() => !AcceptsText(Node) || Node.Has(AccessibilityStates.Disabled);

        private static bool AcceptsText(AccessibilityNode node) => node.Role == AccessibilityRole.TextField && !node.Has(AccessibilityStates.ReadOnly);

        // While a combo box is open its list is all the tree shows, so the box itself is only ever seen closed.
        public void Expand() => Activate();

        public void Collapse()
        {
        }

        public int GetExpandCollapseState() => 0;

        public void ScrollIntoView() => _tree.Run(Node, static control => Screen.BringIntoView(control));
    }
}
#endif
