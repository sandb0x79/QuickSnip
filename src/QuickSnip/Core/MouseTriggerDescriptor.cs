namespace QuickSnip.Core;

public enum MouseTriggerButton
{
    None = 0,
    XButton1 = 1,
    XButton2 = 2,
    Middle = 3,
}

/// <summary>A global mouse-button capture trigger: a spare button plus required keyboard modifiers.</summary>
public readonly record struct MouseTriggerDescriptor(MouseTriggerButton Button, uint Modifiers, string Display)
{
    public static MouseTriggerDescriptor None => new(MouseTriggerButton.None, 0, "");

    public bool IsEnabled => Button != MouseTriggerButton.None;

    public static string ButtonName(MouseTriggerButton button) => button switch
    {
        MouseTriggerButton.XButton1 => "Mouse4",
        MouseTriggerButton.XButton2 => "Mouse5",
        MouseTriggerButton.Middle => "MiddleClick",
        _ => "",
    };

    public static string BuildDisplay(uint modifiers, MouseTriggerButton button) =>
        button == MouseTriggerButton.None ? "" : HotkeyDescriptor.BuildDisplay(modifiers, ButtonName(button));
}
