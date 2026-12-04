using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PyroLauncher.UI.ViewModels;

namespace PyroLauncher.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
    }

    /// <summary>While a keybind row is recording, every key goes to it: nothing else on the page or in the window reacts.</summary>
    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel { Keybinds: { Recording: not null } keybinds }) return;
        e.Handled = true;
        if (KeyText.From(e) is { } gesture) keybinds.Record(gesture);
    }

    /// <summary>Clicking anywhere else stops recording.</summary>
    private void KeybindButton_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: KeybindItem { IsRecording: true } } && DataContext is SettingsViewModel vm)
            vm.Keybinds.CancelRecording();
    }
}
