using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SteamForge.Core.Localization;
using SteamForge.UI.Helpers;

namespace SteamForge.UI.Theme;

public static class Palette
{
    public static readonly Color Bg = Color.Parse("#0D131A");
    public static readonly Color Surface = Color.Parse("#151F2A");
    public static readonly Color SurfaceElevated = Color.Parse("#1C2938");
    public static readonly Color SurfaceHighlight = Color.Parse("#243547");
    public static readonly Color Border = Color.Parse("#2B3E52");
    public static readonly Color Accent = Color.Parse("#66C0F4");
    public static readonly Color AccentBg = Color.Parse("#1A3A52");
    public static readonly Color Success = Color.Parse("#4ADE80");
    public static readonly Color SuccessBg = Color.Parse("#133524");
    public static readonly Color Warning = Color.Parse("#FBBF24");
    public static readonly Color WarningBg = Color.Parse("#3B2D12");
    public static readonly Color Error = Color.Parse("#F87171");
    public static readonly Color ErrorBg = Color.Parse("#3D181B");
    public static readonly Color Text = Color.Parse("#E6EDF3");
    public static readonly Color TextSecondary = Color.Parse("#9FB0C3");
    public static readonly Color TextMuted = Color.Parse("#6E8298");
    public static readonly Color Twitch = Color.Parse("#A970FF");
    public static readonly Color Kick = Color.Parse("#53FC18");

    public static ISolidColorBrush Brush(Color c) => new SolidColorBrush(c);
}

public static class UiIcons
{
    public const string Dashboard = "M3 13h8V3H3v10zm0 8h8v-6H3v6zm10 0h8V11h-8v10zm0-18v6h8V3h-8z";
    public const string Cards = "M20 4H4c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V6c0-1.1-.9-2-2-2zm0 14H4V8h16v10zm-8-7l3 4H9l3-4z";
    public const string Clock = "M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10 10-4.5 10-10S17.5 2 12 2zm0 18c-4.4 0-8-3.6-8-8s3.6-8 8-8 8 3.6 8 8-3.6 8-8 8zm.5-13H11v6l5.2 3.2.8-1.3-4.5-2.7V7z";
    public const string Trophy = "M19 5h-2V3H7v2H5c-1.1 0-2 .9-2 2v1c0 2.55 1.92 4.63 4.39 4.94A5.01 5.01 0 0011 15.9V19H7v2h10v-2h-4v-3.1a5.01 5.01 0 003.61-2.96C19.08 12.63 21 10.55 21 8V7c0-1.1-.9-2-2-2zM5 8V7h2v3.82C5.84 10.4 5 9.3 5 8zm14 0c0 1.3-.84 2.4-2 2.82V7h2v1z";
    public const string Bot = "M12 2a2 2 0 012 2c0 .74-.4 1.39-1 1.73V7h4a3 3 0 013 3v7a3 3 0 01-3 3H7a3 3 0 01-3-3v-7a3 3 0 013-3h4V5.73A2 2 0 0110 4a2 2 0 012-2zm-3 10a1.5 1.5 0 100 3 1.5 1.5 0 000-3zm6 0a1.5 1.5 0 100 3 1.5 1.5 0 000-3z";
    public const string Swap = "M6.99 11L3 15l3.99 4v-3H14v-2H6.99v-3zM21 9l-3.99-4v3H10v2h7.01v3L21 9z";
    public const string Heart = "M12 21.35l-1.45-1.32C5.4 15.36 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5c0 3.78-3.4 6.86-8.55 11.54L12 21.35z";
    public const string Plugin = "M20.5 11H19V7c0-1.1-.9-2-2-2h-4V3.5a2.5 2.5 0 00-5 0V5H4c-1.1 0-1.99.9-1.99 2v3.8H3.5c1.49 0 2.7 1.21 2.7 2.7s-1.21 2.7-2.7 2.7H2V20c0 1.1.9 2 2 2h3.8v-1.5c0-1.49 1.21-2.7 2.7-2.7s2.7 1.21 2.7 2.7V22H17c1.1 0 2-.9 2-2v-4h1.5a2.5 2.5 0 000-5z";
    public const string Network = "M19.35 10.04A7.49 7.49 0 0012 4C9.11 4 6.6 5.64 5.35 8.04A5.994 5.994 0 000 14c0 3.31 2.69 6 6 6h13c2.76 0 5-2.24 5-5 0-2.64-2.05-4.78-4.65-4.96z";
    public const string Tv = "M21 6h-7.59l3.29-3.29L16 2l-4 4-4-4-.71.71L10.59 6H3a2 2 0 00-2 2v12a2 2 0 002 2h18a2 2 0 002-2V8a2 2 0 00-2-2zm0 14H3V8h18v12zM9 10v8l7-4-7-4z";
    public const string Gift = "M20 6h-2.18c.11-.31.18-.65.18-1a2.996 2.996 0 00-5.5-1.65l-.5.67-.5-.68C10.96 2.54 10.05 2 9 2 7.34 2 6 3.34 6 5c0 .35.07.69.18 1H4c-1.11 0-1.99.89-1.99 2L2 19c0 1.11.89 2 2 2h16c1.11 0 2-.89 2-2V8c0-1.11-.89-2-2-2zm-5-2c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zM9 4c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zm11 15H4v-2h16v2zm0-5H4V8h5.08L7 10.83 8.62 12 11 8.76l1-1.36 1 1.36L15.38 12 17 10.83 14.92 8H20v6z";
    public const string Terminal = "M20 4H4a2 2 0 00-2 2v12a2 2 0 002 2h16a2 2 0 002-2V6a2 2 0 00-2-2zm0 14H4V8h16v10zM6 17l4-4-4-4-1.4 1.4L7.2 13l-2.6 2.6L6 17zm6-2h6v2h-6v-2z";
    public const string Settings = "M19.14 12.94c.04-.31.06-.63.06-.94s-.02-.63-.06-.94l2.03-1.58a.49.49 0 00.12-.61l-1.92-3.32a.49.49 0 00-.59-.22l-2.39.96a7.03 7.03 0 00-1.62-.94l-.36-2.54a.484.484 0 00-.48-.41h-3.84c-.24 0-.43.17-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96a.49.49 0 00-.59.22L2.74 8.87c-.12.21-.08.47.12.61l2.03 1.58c-.04.31-.06.63-.06.94s.02.63.06.94l-2.03 1.58a.49.49 0 00-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32a.49.49 0 00-.12-.61l-2.01-1.58zM12 15.6A3.6 3.6 0 1115.6 12 3.6 3.6 0 0112 15.6z";
    public const string Apps = "M4 8h4V4H4v4zm6 12h4v-4h-4v4zm-6 0h4v-4H4v4zm0-6h4v-4H4v4zm6 0h4v-4h-4v4zm6-10v4h4V4h-4zm-6 4h4V4h-4v4zm6 6h4v-4h-4v4zm0 6h4v-4h-4v4z";
    public const string Back = "M20 11H7.83l5.59-5.59L12 4l-8 8 8 8 1.41-1.41L7.83 13H20v-2z";
    public const string Lock = "M18 8h-1V6c0-2.76-2.24-5-5-5S7 3.24 7 6v2H6c-1.1 0-2 .9-2 2v10c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V10c0-1.1-.9-2-2-2zm-6 9c-1.1 0-2-.9-2-2s.9-2 2-2 2 .9 2 2-.9 2-2 2zm3.1-9H8.9V6c0-1.71 1.39-3.1 3.1-3.1s3.1 1.39 3.1 3.1v2z";
    public const string Refresh = "M17.65 6.35A7.958 7.958 0 0012 4c-4.42 0-7.99 3.58-7.99 8s3.57 8 7.99 8c3.73 0 6.84-2.55 7.73-6h-2.08A5.99 5.99 0 0112 18c-3.31 0-6-2.69-6-6s2.69-6 6-6c1.66 0 3.14.69 4.22 1.78L13 11h7V4l-2.35 2.35z";
    public const string Gamepad = "M21 6H3c-1.1 0-2 .9-2 2v8c0 1.1.9 2 2 2h18c1.1 0 2-.9 2-2V8c0-1.1-.9-2-2-2zm-10 7H8v3H6v-3H3v-2h3V8h2v3h3v2zm4.5 2c-.83 0-1.5-.67-1.5-1.5s.67-1.5 1.5-1.5 1.5.67 1.5 1.5-.67 1.5-1.5 1.5zm4-3c-.83 0-1.5-.67-1.5-1.5S18.67 9 19.5 9s1.5.67 1.5 1.5-.67 1.5-1.5 1.5z";
}

public static class Ui
{
    public static PathIcon Icon(string pathData, Color color, double size = 18) => new()
    {
        Data = StreamGeometry.Parse(pathData),
        Foreground = Palette.Brush(color),
        Width = size,
        Height = size,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    public static TextBlock Title(string text, double size = 20) => new()
    {
        Text = L.T(text),
        FontSize = size,
        FontWeight = FontWeight.Bold,
        Foreground = Palette.Brush(Palette.Text),
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock SectionTitle(string text) => new()
    {
        Text = L.T(text),
        FontSize = 15,
        FontWeight = FontWeight.SemiBold,
        Foreground = Palette.Brush(Palette.Text),
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Body(string text, Color? color = null, double size = 13, bool wrap = true, FontWeight? weight = null) => new()
    {
        Text = L.T(text),
        FontSize = size,
        FontWeight = weight ?? FontWeight.Normal,
        Foreground = Palette.Brush(color ?? Palette.Text),
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static TextBlock Muted(string text, double size = 12, bool wrap = true) =>
        Body(text, Palette.TextSecondary, size, wrap);

    /// <summary>For codes, addresses and log lines. It is the only text here that is not translated.</summary>
    public static TextBlock Mono(string text, Color? color = null, double size = 12) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
        Foreground = Palette.Brush(color ?? Palette.Text),
        TextWrapping = TextWrapping.Wrap,
    };

    public static Border Card(Control child, Color? bg = null, double radius = 14, Thickness? padding = null) => new()
    {
        Background = Palette.Brush(bg ?? Palette.Surface),
        BorderBrush = Palette.Brush(Palette.Border),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Padding = padding ?? new Thickness(16),
        Child = child,
    };

    public static Border Pill(string text, Color fg, Color bg, double fontSize = 11) => new()
    {
        Background = Palette.Brush(bg),
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(9, 3),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = L.T(text),
            FontSize = fontSize,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(fg),
        },
    };

    public static Border StatTile(string label, string value, Color? accent = null) => Card(
        Col(4,
            Muted(label, 11, wrap: false),
            new TextBlock
            {
                Text = L.T(value),
                FontSize = 19,
                FontWeight = FontWeight.Bold,
                Foreground = Palette.Brush(accent ?? Palette.Text),
                TextTrimming = TextTrimming.CharacterEllipsis,
            }),
        bg: Palette.SurfaceElevated,
        radius: 12,
        padding: new Thickness(12, 10));

    public static StackPanel Col(double spacing = 10, params Control[] children)
    {
        var sp = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var c in children) sp.Children.Add(c);
        return sp;
    }

    public static StackPanel Row(double spacing = 8, VerticalAlignment align = VerticalAlignment.Center, params Control[] children)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = align };
        foreach (var c in children) sp.Children.Add(c);
        return sp;
    }

    public static WrapPanel Wrap(double hSpacing = 6, double vSpacing = 6, params Control[] children)
    {
        var wp = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = hSpacing, LineSpacing = vSpacing };
        foreach (var c in children) wp.Children.Add(c);
        return wp;
    }

    public static Grid SplitRow(Control left, Control right, double gap = 8)
    {
        var g = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = gap,
        };
        left.VerticalAlignment = VerticalAlignment.Center;
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    /// <summary>Side by side on a wide screen; on a phone the right part goes below, so the left one stays readable.</summary>
    public static Control Adaptive(bool compact, Control left, Control right) =>
        compact ? Col(8, left, right) : SplitRow(left, right);

    /// <summary>Form fields: full width below each other on a phone, a row of steady widths otherwise.</summary>
    public static Panel Fields(bool compact, params Control[] fields)
    {
        if (compact) return Col(6, fields);
        foreach (var f in fields.OfType<TextBox>()) f.MinWidth = 180;
        return Wrap(6, 6, fields);
    }

    /// <summary>A picture with text that wraps in the space next to it.</summary>
    public static Grid Media(Control picture, Control text)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        picture.VerticalAlignment = VerticalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        g.Children.Add(picture);
        g.Children.Add(text);
        return g;
    }

    public static Button PrimaryBtn(string text, Action onClick, bool enabled = true)
    {
        var b = new Button
        {
            Content = L.T(text),
            Background = Palette.Brush(Palette.Accent),
            Foreground = Palette.Brush(Color.Parse("#08111A")),
            FontWeight = FontWeight.SemiBold,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 9),
            IsEnabled = enabled,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button SecondaryBtn(string text, Action onClick, bool enabled = true)
    {
        var b = new Button
        {
            Content = L.T(text),
            Background = Palette.Brush(Palette.SurfaceElevated),
            Foreground = Palette.Brush(Palette.Text),
            BorderBrush = Palette.Brush(Palette.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8),
            IsEnabled = enabled,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button DangerBtn(string text, Action onClick, bool enabled = true)
    {
        var b = new Button
        {
            Content = L.T(text),
            Background = Palette.Brush(Palette.ErrorBg),
            Foreground = Palette.Brush(Palette.Error),
            BorderBrush = Palette.Brush(Color.Parse("#6B262B")),
            BorderThickness = new Thickness(1),
            FontWeight = FontWeight.SemiBold,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8),
            IsEnabled = enabled,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button Chip(string text, bool selected, Action onClick)
    {
        var b = new Button
        {
            Content = L.T(text),
            FontSize = 12,
            Background = Palette.Brush(selected ? Palette.AccentBg : Palette.SurfaceElevated),
            Foreground = Palette.Brush(selected ? Palette.Accent : Palette.TextSecondary),
            BorderBrush = Palette.Brush(selected ? Palette.Accent : Palette.Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(11, 5),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <param name="key">Set it where the same placeholder appears more than once or can change; see <see cref="FormState"/>.</param>
    public static TextBox Input(string placeholder, string initial = "", bool password = false, bool multiline = false, double? minHeight = null, string? key = null)
    {
        var tb = new TextBox
        {
            PlaceholderText = L.T(placeholder),
            Text = initial,
            Background = Palette.Brush(Palette.Bg),
            Foreground = Palette.Brush(Palette.Text),
            BorderBrush = Palette.Brush(Palette.Border),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 8),
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
        };
        if (password) tb.PasswordChar = '•';
        if (minHeight.HasValue) tb.MinHeight = minHeight.Value;
        return FormState.Track(tb, key ?? placeholder);
    }

    /// <summary>Makes the Enter key (also the one on a phone keyboard) do the same as the button next to the box.</summary>
    public static TextBox OnEnter(TextBox box, Action submit)
    {
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            submit();
        };
        return box;
    }

    /// <summary>A check box of a form that is saved with a button.</summary>
    public static CheckBox Check(string text, bool isChecked = false) => FormState.Track(
        new CheckBox { Content = L.T(text), IsChecked = isChecked, Foreground = Palette.Brush(Palette.TextSecondary) }, text);

    /// <param name="key">Set it when the switch is saved later with a button; see <see cref="FormState"/>.</param>
    public static Grid SwitchRow(string title, string subtitle, bool isChecked, Action<bool> onChanged, string? key = null)
    {
        var sw = new ToggleSwitch
        {
            IsChecked = isChecked,
            OnContent = "",
            OffContent = "",
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (key is not null) FormState.Track(sw, key);
        sw.IsCheckedChanged += (_, _) => onChanged(sw.IsChecked == true);
        return SplitRow(
            Col(2,
                Body(title, size: 13, weight: FontWeight.Medium),
                Muted(subtitle, 11)),
            sw);
    }

    public static Border Banner(string text, Color fg, Color bg) => new()
    {
        Background = Palette.Brush(bg),
        BorderBrush = Palette.Brush(fg),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(12, 9),
        Child = Body(text, fg, 12),
    };

    public static ScrollViewer ScrollPage(Control content) => FormState.Track(new ScrollViewer
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        Content = new Border
        {
            Padding = new Thickness(16),
            Child = content,
        },
    }, "page");
}
