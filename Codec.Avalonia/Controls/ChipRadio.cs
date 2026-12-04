using Avalonia.Controls.Primitives;

namespace Codec.Controls;

/// <summary>
/// A chip that is one of an exclusive set: clicking it selects it, and clicking it again keeps it
/// selected. Only the view model's value deselects it, so the set can never end up empty.
/// </summary>
public sealed class ChipRadio : ToggleButton
{
    protected override Type StyleKeyOverride => typeof(ToggleButton);

    protected override void Toggle()
    {
        if (IsChecked != true)
            IsChecked = true;
    }
}
