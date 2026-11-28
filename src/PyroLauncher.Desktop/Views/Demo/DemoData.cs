using Avalonia.Media;
using PyroLauncher.UI;

namespace PyroLauncher.Desktop.Views.Demo;

/// <summary>Made-up content for the onboarding demo UI (never touches real instances or accounts).</summary>
public record DemoItem(string Name, string Sub, string Extra, string Color, bool On = true, bool Highlight = false)
{
    public string Initial => Name[..1];
    public IBrush Tint { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color));
    // Discover projects only.
    public string Author { get; init; } = "";
    public string Updated { get; init; } = "";
    public string Released { get; init; } = "";
    // Server packs only.
    public string Players { get; init; } = "";
    public string Memory { get; init; } = "";
}

public static class DemoData
{
    public static readonly DemoItem[] Instances =
    [
        new("Vanilla+", "1.21.4 · Fabric", "12h 40m played", "#FF3E7C4F", Highlight: true),
        new("Create: Steam 'n' Rails", "1.20.1 · Forge", "31h 05m played", "#FF8A5A2E"),
        new("Skyblock with friends", "1.21.1 · NeoForge", "4h 12m played", "#FF3A5F8F"),
        new("Pure survival", "1.21.4 · Vanilla", "Never played", "#FF6B4A8A"),
    ];

    public static readonly DemoItem[] Mods =
    [
        new("Sodium", "by CaffeineMC", "0.6.13", "#FF4F9A6B"),
        new("Lithium", "by CaffeineMC", "0.15.1", "#FF4F7FA8"),
        new("Iris Shaders", "by coderbot", "1.8.8", "#FF7A5AB0", Highlight: true),
        new("Mod Menu", "by Prospector", "13.0.3", "#FF9A7B3E"),
        new("Xaero's Minimap", "by xaero96", "25.2.0", "#FF3E8A8A", false),
        new("Fabric API", "by modmuss50", "0.119.2", "#FF8A6F5A"),
    ];

    public static readonly DemoItem[] Projects =
    [
        new("Fabulously Optimized", "Improve your graphics and performance with this simple modpack.", "8.4M", "#FF3E7CA8") { Author = "by robotkoer", Updated = "2 Nov", Released = "2020" },
        new("Cobblemon Official", "Explore the world, catch and battle creatures with friends.", "3.1M", "#FFB0483E") { Author = "by Cobblemon", Updated = "18 Oct", Released = "2023" },
        new("Adrenaserver", "Lightweight, fast server-side optimisation pack.", "1.9M", "#FF5A8A3E") { Author = "by skywardmc", Updated = "9 Nov", Released = "2022" },
        new("Better Adventures", "Exploration focused pack with new dungeons and biomes.", "1.2M", "#FF8A5AA8") { Author = "by Wanderer", Updated = "27 Sep", Released = "2023" },
        new("Create Astral", "Space themed tech progression built around Create.", "960k", "#FF2E6F8A") { Author = "by Laskyyy", Updated = "4 Aug", Released = "2022" },
        new("Prominence II", "Big RPG pack with quests, bosses and magic.", "740k", "#FF9A7B3E") { Author = "by Lunar", Updated = "12 Nov", Released = "2023" },
    ];

    public static readonly DemoItem[] Servers =
    [
        new("Survival SMP", "1.21.4 · Fabric", "Running", "#FF3E7C4F", true) { Players = "3/20", Memory = "4 GB" },
        new("Create server", "1.20.1 · Forge", "Stopped", "#FF8A5A2E", false) { Players = "0/10", Memory = "6 GB" },
        new("Minigames", "1.21.1 · Paper", "Stopped", "#FF3A5F8F", false) { Players = "0/40", Memory = "2 GB" },
    ];

    public static readonly DemoItem[] Presets =
    [
        new("Performance", "Sodium, Lithium, FerriteCore, ModernFix", "9 mods", "#FF4F9A6B"),
        new("Quality of life", "Mod Menu, JEI, Jade, AppleSkin", "14 mods", "#FF9A7B3E"),
        new("Shaders", "Iris, Complementary Reimagined", "2 items", "#FF7A5AB0"),
    ];

    public static readonly DemoItem[] Downloads =
    [
        new("Create: Steam 'n' Rails", "Downloading mods · 84 / 212", "40", "#FF8A5A2E"),
        new("Java 21 (Adoptium)", "Extracting", "85", "#FF3A5F8F"),
        new("Iris Shaders 1.8.8", "Done", "100", "#FF7A5AB0"),
    ];
}
