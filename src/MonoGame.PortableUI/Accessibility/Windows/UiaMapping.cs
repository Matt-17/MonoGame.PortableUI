#if !ANDROID
using System.Globalization;

namespace MonoGame.PortableUI.Accessibility.Windows
{
    /// <summary>What an <see cref="AccessibilityNode"/> is in UI Automation terms.</summary>
    internal static class UiaMapping
    {
        public static int ControlType(AccessibilityRole role) => role switch
        {
            // A switch has no type of its own; like in WinUI it is a button that toggles.
            AccessibilityRole.Button or AccessibilityRole.ToggleButton or AccessibilityRole.Switch => Uia.ButtonType,
            AccessibilityRole.Link => Uia.HyperlinkType,
            AccessibilityRole.CheckBox => Uia.CheckBoxType,
            AccessibilityRole.RadioButton => Uia.RadioButtonType,
            AccessibilityRole.Slider => Uia.SliderType,
            AccessibilityRole.ProgressBar => Uia.ProgressBarType,
            AccessibilityRole.TextField => Uia.EditType,
            AccessibilityRole.ComboBox => Uia.ComboBoxType,
            AccessibilityRole.List => Uia.ListType,
            AccessibilityRole.ListItem => Uia.ListItemType,
            AccessibilityRole.TabList => Uia.TabType,
            AccessibilityRole.Tab => Uia.TabItemType,
            AccessibilityRole.Image => Uia.ImageType,
            _ => Uia.TextType
        };

        /// <summary>A pattern belongs to what the control is; a disabled one keeps it and refuses the action.</summary>
        public static bool Supports(AccessibilityNode node, int pattern) => pattern switch
        {
            Uia.InvokePattern => node.Role is AccessibilityRole.Button or AccessibilityRole.Link or AccessibilityRole.Tab or AccessibilityRole.ListItem,
            Uia.TogglePattern => node.Role is AccessibilityRole.CheckBox or AccessibilityRole.ToggleButton or AccessibilityRole.Switch,
            Uia.SelectionItemPattern => node.Role is AccessibilityRole.RadioButton or AccessibilityRole.Tab or AccessibilityRole.ListItem,
            Uia.RangeValuePattern => node.Range != null && node.Role is AccessibilityRole.Slider or AccessibilityRole.ProgressBar,
            Uia.ValuePattern => node.Role == AccessibilityRole.TextField || node.Value != null,
            Uia.ExpandCollapsePattern => node.Role == AccessibilityRole.ComboBox,
            Uia.ScrollItemPattern => node.InScrollViewer,
            _ => false
        };

        public static bool IsSelected(AccessibilityNode node)
            => node.Has(node.Role == AccessibilityRole.RadioButton ? AccessibilityStates.Checked : AccessibilityStates.Selected);

        public static int ToggleState(AccessibilityNode node) => node.Has(AccessibilityStates.Checked) ? 1 : 0;

        /// <summary>Empty for what UI Automation answers itself (or from the window).</summary>
        public static UiaVariant Property(AccessibilityNode node, int property, bool hasFocus)
        {
            switch (property)
            {
                case Uia.ControlTypeProperty:
                    return UiaVariant.From(ControlType(node.Role));
                case Uia.NameProperty:
                    return UiaVariant.From(node.Label);
                case Uia.HelpTextProperty:
                    return UiaVariant.From(node.Hint);
                case Uia.AutomationIdProperty:
                    return UiaVariant.From(node.Id.ToString(CultureInfo.InvariantCulture));
                case Uia.FrameworkIdProperty:
                    return UiaVariant.From(UiaRoot.FrameworkId);
                case Uia.IsControlElementProperty:
                case Uia.IsContentElementProperty:
                    return UiaVariant.From(true);
                case Uia.IsEnabledProperty:
                    return UiaVariant.From(!node.Has(AccessibilityStates.Disabled));
                case Uia.IsKeyboardFocusableProperty:
                    return UiaVariant.From((node.Actions & AccessibilityActions.Focus) != 0);
                case Uia.HasKeyboardFocusProperty:
                    return UiaVariant.From(hasFocus);
                case Uia.IsPasswordProperty:
                    return UiaVariant.From(node.Has(AccessibilityStates.Password));
                case Uia.IsOffscreenProperty:
                    return UiaVariant.From(node.IsOffscreen);
                case Uia.LiveSettingProperty:
                    return UiaVariant.From(node.IsLiveRegion ? 1 : 0);
                case Uia.HeadingLevelProperty:
                    return UiaVariant.From(Uia.HeadingLevelNone + node.HeadingLevel);
                default:
                    return default;
            }
        }
    }
}
#endif
