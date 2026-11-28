using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using PyroLauncher.UI;

namespace PyroLauncher.Desktop;

/// <summary>Gives every button in the launcher its sound, so views don't have to. <c>l:Sfx.Silent="True"</c> opts one out.</summary>
public sealed class Sfx
{
    public static readonly AttachedProperty<bool> SilentProperty = AvaloniaProperty.RegisterAttached<Sfx, Button, bool>("Silent");

    public static void SetSilent(Button button, bool value) => button.SetValue(SilentProperty, value);
    public static bool GetSilent(Button button) => button.GetValue(SilentProperty);

    private static readonly string[] NavigationClasses = ["nav", "section", "tab", "segment"];

    /// <summary>Call once at startup. Click events cover the mouse, touch and the keyboard alike.</summary>
    public static void Install() =>
        Button.ClickEvent.AddClassHandler<Button>(OnClick, RoutingStrategies.Bubble, handledEventsToo: true);

    private static void OnClick(Button button, RoutedEventArgs e)
    {
        // The event bubbles through parents that are buttons too; only the pressed one makes a sound.
        // Repeat buttons are the arrows of scroll bars and number boxes and fire continuously.
        if (e.Source != button || button is RepeatButton || GetSilent(button)) return;
        SoundService.Play(
            button is ToggleSwitch or CheckBox ? SoundKind.Toggle
            : NavigationClasses.Any(button.Classes.Contains) ? SoundKind.Navigate
            : SoundKind.Click);
    }
}
