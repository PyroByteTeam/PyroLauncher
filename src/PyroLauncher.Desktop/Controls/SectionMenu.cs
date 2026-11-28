using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PyroLauncher.Core;

namespace PyroLauncher.Desktop.Controls;

/// <summary>One section of a <see cref="SectionMenu"/>: an icon and a name.</summary>
public class SectionItem : RadioButton
{
    public static readonly StyledProperty<string> KeyProperty = AvaloniaProperty.Register<SectionItem, string>(nameof(Key), "");
    public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<SectionItem, string>(nameof(Title), "");
    public static readonly StyledProperty<string> GlyphProperty = AvaloniaProperty.Register<SectionItem, string>(nameof(Glyph), "");
    public static readonly StyledProperty<string> GroupProperty = AvaloniaProperty.Register<SectionItem, string>(nameof(Group), "");

    public string Key { get => GetValue(KeyProperty); set => SetValue(KeyProperty, value); }
    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    /// <summary>Heading this item is listed under in the side list.</summary>
    public string Group { get => GetValue(GroupProperty); set => SetValue(GroupProperty, value); }

    internal TextBlock Icon { get; } = new() { Classes = { "icon" } };
    internal TextBlock Label { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _layout;

    protected override Type StyleKeyOverride => typeof(RadioButton);

    public SectionItem()
    {
        Classes.Add("section");
        Icon[!TextBlock.TextProperty] = this[!GlyphProperty];
        Label[!TextBlock.TextProperty] = this[!TitleProperty];
        Icon.Bind(TextBlock.FontSizeProperty, FontScale.Bind(nameof(FontScale.TabFont), 16d));
        Label.Bind(TextBlock.FontSizeProperty, FontScale.Bind(nameof(FontScale.TabFont), 14d));
        Grid.SetColumn(Label, 1);
        _layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { Icon, Label } };
        Content = _layout;
    }

    internal void SetMode(bool side, double scale)
    {
        Classes.Set("side", side);
        Classes.Set("bar", !side);
        _layout.HorizontalAlignment = side ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        Label.TextWrapping = side ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Label.Margin = new Thickness(Math.Round((side ? 10 : 8) * scale), 0, 0, 0);
        if (side) Label.IsVisible = true;
        // The name is only hidden in the collapsed top bar, so that is the only time a tooltip adds anything.
        ToolTip.SetTip(this, side || Label.IsVisible ? null : Title);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (Parent is not SectionMenu menu) return;
        if (change.Property == IsCheckedProperty) menu.OnItemChecked(this);
        else if (change.Property == TitleProperty || change.Property == GroupProperty || change.Property == IsVisibleProperty) menu.Refresh();
    }
}

/// <summary>
/// The section switcher of the Settings, instance and server pack pages, in the style picked in Settings → Appearance:
/// <list type="bullet">
/// <item>Top bar: every name when they fit, otherwise only the selected one keeps its name and the rest become icons.</item>
/// <item>Side list: a vertical list with group headings beside the content.</item>
/// </list>
/// Slot sizes never depend on which item is selected (except for the selected slot itself, which is always as wide as the
/// longest name), so choosing a section does not nudge the others. Overflow in either style scrolls with the mouse wheel.
/// </summary>
public class SectionMenu : Panel
{
    public static readonly StyledProperty<string> SelectedProperty =
        AvaloniaProperty.Register<SectionMenu, string>(nameof(Selected), "", defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<SectionMenuStyle?> ForcedStyleProperty =
        AvaloniaProperty.Register<SectionMenu, SectionMenuStyle?>(nameof(ForcedStyle));
    public static readonly StyledProperty<double> BarInsetProperty = AvaloniaProperty.Register<SectionMenu, double>(nameof(BarInset));

    /// <summary>Key of the open section.</summary>
    public string Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    /// <summary>Overrides the user's choice (onboarding previews).</summary>
    public SectionMenuStyle? ForcedStyle { get => GetValue(ForcedStyleProperty); set => SetValue(ForcedStyleProperty, value); }
    /// <summary>Space kept free right of the top bar, to line it up with content that has a scroll bar gutter.</summary>
    public double BarInset { get => GetValue(BarInsetProperty); set => SetValue(BarInsetProperty, value); }

    public bool IsSide => (ForcedStyle ?? SettingsService.Current.MenuStyle) == SectionMenuStyle.SideList;

    private const double Pad = 4, Gap = 4;
    private readonly Border _chrome = new();
    private readonly List<TextBlock> _headings = [];
    private readonly List<(Control Control, Rect Rect)> _slots = [];
    private double _offset, _extent;
    private bool _revealSelected = true;

    private IEnumerable<SectionItem> Items => Children.OfType<SectionItem>();

    public SectionMenu()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Children.Add(_chrome);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SettingsService.AppearanceChanged += Refresh;
        FontScale.Instance.PropertyChanged += OnScaleChanged;
        SyncChecked();
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SettingsService.AppearanceChanged -= Refresh;
        FontScale.Instance.PropertyChanged -= OnScaleChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScaleChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Refresh();

    internal void Refresh()
    {
        InvalidateMeasure();
        (Parent as Control)?.InvalidateMeasure();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedProperty)
        {
            _revealSelected = true;
            SyncChecked();
            InvalidateMeasure();
        }
        else if (change.Property == ForcedStyleProperty || change.Property == BarInsetProperty) Refresh();
    }

    private void SyncChecked()
    {
        foreach (var item in Items.ToList()) item.SetCurrentValue(SectionItem.IsCheckedProperty, item.Key == Selected);
    }

    internal void OnItemChecked(SectionItem item)
    {
        if (item.IsChecked == true && item.Key != Selected) SetCurrentValue(SelectedProperty, item.Key);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var max = Math.Max(0, _extent - (IsSide ? Bounds.Height : Bounds.Width));
        if (max <= 0) return;
        _offset = Math.Clamp(_offset - (e.Delta.Y + e.Delta.X) * 48, 0, max);
        InvalidateArrange();
        e.Handled = true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _slots.Clear();
        var items = Items.Where(i => i.IsVisible).ToList();
        var side = IsSide;
        var scale = FontScale.Instance.Tab;
        _chrome.Classes.Set("sectionSide", side);
        _chrome.Classes.Set("sectionBar", !side);
        foreach (var i in Items) i.SetMode(side, scale);
        return side ? MeasureSide(items, availableSize, scale) : MeasureBar(items, availableSize, scale);
    }

    private Size MeasureBar(List<SectionItem> items, Size available, double scale)
    {
        foreach (var h in _headings) h.IsVisible = false;
        var width = double.IsFinite(available.Width) ? Math.Floor(available.Width) : 800;
        var pad = Math.Round(12 * scale);
        var height = Math.Round(34 * scale);

        // Natural width of every item with its name, measured independently of what is currently shown.
        var icon = Math.Ceiling(16 * FontScale.Instance.TabFont);
        var natural = items.Select(i =>
        {
            var text = new FormattedText(i.Title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(i.Label.FontFamily, FontStyle.Normal, i.FontWeight), 14 * FontScale.Instance.TabFont, Brushes.White);
            height = Math.Max(height, Math.Ceiling(text.Height) + 12);
            return Math.Ceiling(pad * 2 + icon + Math.Round(8 * scale) + text.Width) + 1;
        }).ToList();

        var room = width - Pad * 2 - Gap * Math.Max(0, items.Count - 1);
        var widths = new double[items.Count];
        var selected = items.FindIndex(i => i.Key == Selected);
        var collapsed = natural.Sum() > room;
        if (!collapsed && items.Count > 0)
        {
            var extra = Math.Floor((room - natural.Sum()) / items.Count);
            for (var i = 0; i < items.Count; i++) widths[i] = natural[i] + extra;
            widths[^1] += room - widths.Sum();
        }
        else if (items.Count > 0)
        {
            var longest = natural.Max();
            var smallest = pad * 2 + icon;
            var others = Math.Max(1, items.Count - 1);
            var other = Math.Max(smallest, Math.Floor((room - longest) / others));
            Array.Fill(widths, other);
            // The rounding leftover goes to the selected slot, so all the others keep exactly the same width.
            if (selected >= 0) widths[selected] = Math.Max(longest, room - other * (items.Count - 1));
        }

        var x = Pad;
        for (var i = 0; i < items.Count; i++)
        {
            items[i].Label.IsVisible = !collapsed || i == selected;
            items[i].SetMode(false, scale);
            items[i].Measure(new Size(widths[i], height));
            _slots.Add((items[i], new Rect(x, Pad, widths[i], height)));
            x += widths[i] + Gap;
        }
        _extent = items.Count > 0 ? x - Gap + Pad : 0;
        _chrome.Measure(new Size(width, height + Pad * 2));
        return new Size(width, height + Pad * 2);
    }

    private Size MeasureSide(List<SectionItem> items, Size available, double scale)
    {
        var width = Math.Clamp(Math.Round(190 * scale), 168, 232);
        var inner = width - 10; // the line and the gap before it
        var y = 0d;
        var used = 0;
        string? group = null;
        foreach (var item in items)
        {
            if (item.Group != group && item.Group.Length > 0)
            {
                if (used == _headings.Count)
                {
                    var added = new TextBlock { Classes = { "overline" } };
                    _headings.Add(added);
                    Children.Add(added);
                }
                var heading = _headings[used++];
                heading.IsVisible = true;
                heading.Text = item.Group.ToUpper(CultureInfo.CurrentCulture);
                heading.TextTrimming = TextTrimming.CharacterEllipsis;
                heading.Margin = new Thickness(10, y == 0 ? 2 : 12, 0, 5);
                heading.Measure(new Size(inner, double.PositiveInfinity));
                _slots.Add((heading, new Rect(0, y, inner, heading.DesiredSize.Height)));
                y += heading.DesiredSize.Height;
            }
            group = item.Group;
            item.Measure(new Size(inner, double.PositiveInfinity));
            _slots.Add((item, new Rect(0, y, inner, item.DesiredSize.Height)));
            y += item.DesiredSize.Height + 2;
        }
        for (var i = used; i < _headings.Count; i++) _headings[i].IsVisible = false;
        _extent = y;
        var height = double.IsFinite(available.Height) ? available.Height : y;
        _chrome.Measure(new Size(width, height));
        return new Size(width, Math.Min(y, height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var side = IsSide;
        var view = side ? finalSize.Height : finalSize.Width;
        var max = Math.Max(0, _extent - view);
        if (_revealSelected && view > 0)
        {
            _revealSelected = false;
            if (_slots.FirstOrDefault(s => s.Control is SectionItem i && i.Key == Selected) is { Control: not null } slot)
            {
                var (from, to) = side ? (slot.Rect.Top, slot.Rect.Bottom) : (slot.Rect.Left, slot.Rect.Right);
                if (from < _offset) _offset = from;
                else if (to > _offset + view) _offset = to - view;
            }
        }
        _offset = Math.Clamp(_offset, 0, max);
        _chrome.Arrange(new Rect(finalSize));
        foreach (var (control, rect) in _slots)
            control.Arrange(rect.Translate(side ? new Vector(0, -_offset) : new Vector(-_offset, 0)));
        return finalSize;
    }
}

/// <summary>Places a <see cref="SectionMenu"/> above or beside the page content, depending on its style.</summary>
public class SectionShell : Panel
{
    private const double Below = 18, Beside = 22;

    private SectionMenu? Menu => Children.OfType<SectionMenu>().FirstOrDefault();

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Menu is not { } menu) return base.MeasureOverride(availableSize);
        var side = menu.IsSide;
        menu.Measure(side ? availableSize : new Size(Math.Max(0, availableSize.Width - menu.BarInset), double.PositiveInfinity));
        var used = side ? new Size(menu.DesiredSize.Width + Beside, 0) : new Size(0, menu.DesiredSize.Height + Below);
        var room = new Size(Math.Max(0, availableSize.Width - used.Width), Math.Max(0, availableSize.Height - used.Height));
        var size = new Size();
        foreach (var c in Children)
        {
            if (c == menu) continue;
            c.Measure(room);
            size = new Size(Math.Max(size.Width, c.DesiredSize.Width), Math.Max(size.Height, c.DesiredSize.Height));
        }
        return new Size(size.Width + used.Width, Math.Max(size.Height + used.Height, menu.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Menu is not { } menu) return base.ArrangeOverride(finalSize);
        Rect content;
        if (menu.IsSide)
        {
            var w = menu.DesiredSize.Width;
            menu.Arrange(new Rect(0, 0, w, finalSize.Height));
            content = new Rect(w + Beside, 0, Math.Max(0, finalSize.Width - w - Beside), finalSize.Height);
        }
        else
        {
            var h = menu.DesiredSize.Height;
            menu.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - menu.BarInset), h));
            content = new Rect(0, h + Below, finalSize.Width, Math.Max(0, finalSize.Height - h - Below));
        }
        foreach (var c in Children)
            if (c != menu) c.Arrange(content);
        return finalSize;
    }
}
