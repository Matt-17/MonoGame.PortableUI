namespace MonoGame.PortableUI.Controls
{
    /// <summary>Where a control's <see cref="Control.ToolTip"/> appears.</summary>
    public enum ToolTipPlacement
    {
        /// <summary>Beside the pointer, following it.</summary>
        Pointer,

        /// <summary>Centred above the control, or below it where the top of the screen is too close.</summary>
        Above,

        /// <summary>Centred below the control, or above it where the bottom of the screen is too close.</summary>
        Below
    }
}
