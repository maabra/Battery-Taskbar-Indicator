using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

/// <summary>Builders for the labelled inputs that the settings window and the theme manager share.</summary>
internal static class Form
{
    public static TextBlock Heading(string text) => new() { Text = text, Classes = { "section-header" }, VerticalAlignment = VerticalAlignment.Center };

    public static TextBlock Hint(string text) => new() { Text = text, FontSize = 11, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap };

    public static Border Card(string header, params Control[] children)
    {
        var panel = new StackPanel { Spacing = 10, Children = { Heading(header) } };
        panel.Children.AddRange(children);
        return new Border { Classes = { "card" }, Child = panel };
    }

    public static Button Button(string text, Action onClick, string style = "blocky", string? tip = null)
    {
        var button = new Button { Content = text, Classes = { style } };
        button.Click += (_, _) => onClick();
        if (tip is not null) ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>A button for an action that shows a dialog; the action must not throw.</summary>
    public static Button Button(string text, Func<Task> onClick, string style = "blocky")
        => Button(text, () => { _ = onClick(); }, style);

    public static WrapPanel ButtonRow(params Button[] buttons)
    {
        var row = new WrapPanel();
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 0, 8, 8);
            row.Children.Add(button);
        }
        return row;
    }

    public static StackPanel Row(string label, Control input)
    {
        Avalonia.Automation.AutomationProperties.SetName(input, label);
        return new StackPanel { Spacing = 4, Children = { Label(label), input } };
    }

    private static TextBlock Label(string text) => new() { Text = text, FontSize = 12, Foreground = Ui.Text };

    public static ToggleSwitch Toggle(string label, bool value, Action<bool> onChanged)
    {
        var toggle = new ToggleSwitch { OnContent = label, OffContent = label, IsChecked = value, FontSize = 12, MinHeight = 0 };
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        return toggle;
    }

    /// <summary>The switch for the number in the icon. It is off limits, with a reason, for looks without a number.</summary>
    public static Control PercentToggle(GroupLayout layout, IconStyle style, bool value, Action<bool> onChanged)
    {
        var toggle = Toggle("Show the percentage", value, onChanged);
        if (IconRenderer.ShowsNumber(layout, style)) return toggle;
        toggle.IsEnabled = false;
        return new StackPanel { Children = { toggle, Hint("This look has no number. The tooltip always shows it.") } };
    }

    /// <summary>A slider with its value at the end of the label line.</summary>
    public static StackPanel Slider(string label, double min, double max, double step, double value, Func<double, string> format, Action<double> onChanged)
        => Slider(label, min, max, step, value, format, onChanged, out _);

    public static StackPanel Slider(string label, double min, double max, double step, double value, Func<double, string> format, Action<double> onChanged, out Slider slider)
    {
        var shown = new TextBlock { Text = format(value), FontSize = 12, FontWeight = FontWeight.SemiBold, [DockPanel.DockProperty] = Dock.Right };
        slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            TickFrequency = step,
            SmallChange = step,
            LargeChange = step * 5,
            IsSnapToTickEnabled = true,
            MinHeight = 0
        };
        Avalonia.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) =>
        {
            // Snapping adds up binary fractions (0.30000000000000004).
            var rounded = Math.Round(e.NewValue, 4);
            shown.Text = format(rounded);
            onChanged(rounded);
        };
        return new StackPanel { Children = { new DockPanel { Children = { shown, Label(label) } }, slider } };
    }

    /// <summary>A drop-down for an enum with readable names.</summary>
    public static ComboBox Choice<T>(T value, Action<T> onChanged) where T : struct, Enum
        => Choice(Enum.GetValues<T>().Select(v => (v, Friendly(v))).ToList(), value, onChanged);

    public static ComboBox Choice<T>(IReadOnlyList<(T Value, string Label)> options, T value, Action<T> onChanged)
    {
        var combo = new ComboBox
        {
            ItemsSource = options.Select(o => o.Label).ToList(),
            SelectedIndex = options.ToList().FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, value)),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 230,
            FontSize = 12
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) onChanged(options[combo.SelectedIndex].Value);
        };
        return combo;
    }

    public static ColorPicker Color(string hex, Action<string> onChanged)
    {
        var picker = new ColorPicker { Color = ParseColor(hex), Width = 150, HorizontalAlignment = HorizontalAlignment.Left };
        picker.ColorChanged += (_, e) => onChanged($"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}");
        return picker;
    }

    public static Color ParseColor(string hex) => Avalonia.Media.Color.TryParse(hex, out var color) ? color : Colors.Gray;

    /// <summary>
    /// Pickers for the state colors. Only the ones in use are shown: a level ramp replaces the
    /// banded colors while discharging.
    /// </summary>
    public static StackPanel Palette(StateColorsConfig colors, Action<string, Action> edit)
    {
        var body = new StackPanel { Spacing = 10 };
        void Fill()
        {
            body.Children.Clear();
            body.Children.Add(Toggle("Blend the color with the level", colors.UseLevelRamp, on =>
            {
                edit("ramp", () => colors.UseLevelRamp = on);
                Fill();
            }));

            var grid = new WrapPanel { ItemWidth = 165, Orientation = Orientation.Horizontal };
            void Add(string label, string value, Action<string> set)
            {
                var row = Row(label, Color(value, hex => edit($"color:{label}", () => set(hex))));
                row.Margin = new Thickness(0, 0, 10, 10);
                grid.Children.Add(row);
            }
            if (colors.UseLevelRamp)
            {
                Add("0%", colors.RampRed, v => colors.RampRed = v);
                Add("25%", colors.RampOrange, v => colors.RampOrange = v);
                Add("50%", colors.RampYellow, v => colors.RampYellow = v);
                Add("75%", colors.RampLime, v => colors.RampLime = v);
                Add("100%", colors.RampGreen, v => colors.RampGreen = v);
            }
            else
            {
                Add("Full", colors.Full, v => colors.Full = v);
                Add("Normal", colors.Normal, v => colors.Normal = v);
                Add("Low", colors.Low, v => colors.Low = v);
                Add("Critical", colors.Critical, v => colors.Critical = v);
            }
            Add("Charging", colors.Charging, v => colors.Charging = v);
            Add("Offline", colors.Disconnected, v => colors.Disconnected = v);
            Add("Unknown level", colors.Unknown, v => colors.Unknown = v);
            body.Children.Add(grid);
        }
        Fill();
        return body;
    }

    public static TextBox LogBox(string text, double height) => new()
    {
        Text = text,
        IsReadOnly = true,
        AcceptsReturn = true,
        Height = height,
        FontFamily = Ui.Mono,
        FontSize = 11
    };

    /// <summary>The colors that characterize a theme, as small squares.</summary>
    public static StackPanel Swatches(StateColorsConfig c)
    {
        string[] hexes = c.UseLevelRamp
            ? [c.RampRed, c.RampOrange, c.RampYellow, c.RampLime, c.RampGreen]
            : [c.Critical, c.Low, c.Normal, c.Full, c.Charging];
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        foreach (var hex in hexes)
            row.Children.Add(new Border { Width = 8, Height = 12, Background = new SolidColorBrush(ParseColor(hex)) });
        return row;
    }

    /// <summary>"SilhouetteRing" becomes "Silhouette ring".</summary>
    public static string Friendly(Enum value)
    {
        switch (value)
        {
            case GroupLayout.Grid2x2: return "Grid 2 × 2";
            case IconStyle.Win11: return "Windows 11";
            case DeviceCategory.Case: return "Charging case";
        }
        var name = value.ToString();
        var words = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])) words.Append(' ').Append(char.ToLowerInvariant(name[i]));
            else words.Append(name[i]);
        }
        return words.ToString();
    }

    public static string Percent(double value) => value.ToString("0", CultureInfo.CurrentCulture) + "%";
    public static string Fraction(double value) => (value * 100).ToString("0", CultureInfo.CurrentCulture) + "%";
    public static string Pixels(double value) => value.ToString("0.##", CultureInfo.CurrentCulture) + " px";
}
