using Avalonia.Controls;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop.Views.Demo;

public partial class DemoInstance : UserControl
{
    public DemoInstance() => InitializeComponent();

    /// <summary>"tabs" (top bar) or "side" (side list).</summary>
    public string Variant
    {
        set => Menu.ForcedStyle = value == "side" ? SectionMenuStyle.SideList : SectionMenuStyle.TopBar;
    }

    public bool ModsAsGrid
    {
        set
        {
            ModList.IsVisible = !value;
            ModGrid.IsVisible = value;
        }
    }
}
