using Avalonia.Controls;

namespace PyroLauncher.Desktop.Controls;

/// <summary>
/// The light sweep inside a <c>Border.skeleton</c> placeholder (styled in Theme.axaml). A type of its own so the looping
/// animation's selector matches only these, not every Border in the window.
/// </summary>
public class Shine : Border;
