using System.Globalization;
using Avalonia.Controls;
using TrayCharge.Core.Safety;

namespace TrayCharge.App;

public sealed partial class SettingsWindow
{
    private const int HistoryRows = 100;

    private Control BuildAlertsTab()
    {
        var alerts = _controller.Config.Alerts;
        var panel = new StackPanel { Spacing = 14 };

        // The three levels must stay in order; moving one pushes the others along.
        Slider warning = null!, critical = null!, emergency = null!;
        void Levels(int w, int c, int e)
        {
            if ((w, c, e) == (alerts.Warning, alerts.Critical, alerts.Emergency)) return;
            Edit("levels", () => (alerts.Warning, alerts.Critical, alerts.Emergency) = (w, c, e));
            (warning.Value, critical.Value, emergency.Value) = (w, c, e);
        }
        panel.Children.Add(Form.Card("LOW BATTERY",
            Form.Slider("First warning at", 5, 80, 1, alerts.Warning, Form.Percent, v =>
                Levels((int)v, Math.Min(alerts.Critical, (int)v - 1), Math.Min(alerts.Emergency, (int)v - 2)), out warning),
            Form.Slider("Second warning at", 2, 70, 1, alerts.Critical, Form.Percent, v =>
                Levels(Math.Max(alerts.Warning, (int)v + 1), (int)v, Math.Min(alerts.Emergency, (int)v - 1)), out critical),
            Form.Slider("Last warning at", 1, 60, 1, alerts.Emergency, Form.Percent, v =>
                Levels(Math.Max(alerts.Warning, (int)v + 2), Math.Max(alerts.Critical, (int)v + 1), (int)v), out emergency),
            Form.Hint("A device can have its own first warning level. Select it under Devices to change it.")));

        var charged = new List<Control>
        {
            Form.Toggle("Tell me when a device has charged", alerts.ChargedNotifyPct > 0, on =>
            {
                Edit("charged-on", () => alerts.ChargedNotifyPct = on ? 80 : 0);
                RefreshContent();
            })
        };
        if (alerts.ChargedNotifyPct > 0)
        {
            charged.Add(Form.Slider("Charged means", 50, 100, 5, alerts.ChargedNotifyPct, Form.Percent, v => Edit("charged", () => alerts.ChargedNotifyPct = (int)v)));
            charged.Add(Form.Hint("Unplugging at about 80% is gentler on lithium batteries than charging to 100%."));
        }
        charged.Add(Form.Slider("Remind me to unplug after", 0, 480, 15, alerts.OverchargeReminderMinutes,
            v => v == 0 ? "never" : v < 60 ? $"{v:0} min at 100%" : $"{v / 60:0.##} h at 100%",
            v => Edit("overcharge", () => alerts.OverchargeReminderMinutes = (int)v)));
        panel.Children.Add(Form.Card("CHARGING", [.. charged]));

        panel.Children.Add(Form.Card("BATTERY PROBLEMS",
            Form.Slider("Fast drain: warn when 5 minutes cost", 5, 60, 5, alerts.DrainPctIn5Min, Form.Percent, v => Edit("drain", () => alerts.DrainPctIn5Min = (int)v)),
            Form.Slider("Stuck level: warn when it stays the same for", 1, 48, 1, alerts.StuckReadingHours, v => $"{v:0} h", v => Edit("stuck", () => alerts.StuckReadingHours = (int)v))));

        var quiet = alerts.QuietHours;
        var delivery = new List<Control>
        {
            Form.Toggle("Play a sound", alerts.Sound, v => Edit("sound", () => alerts.Sound = v)),
            Form.Toggle("Wait until fullscreen apps and games are closed", alerts.SuppressInFullscreen, v => Edit("fullscreen", () => alerts.SuppressInFullscreen = v)),
            Form.Toggle("Quiet hours", quiet.Enabled, v =>
            {
                Edit("quiet", () => quiet.Enabled = v);
                RefreshContent();
            })
        };
        if (quiet.Enabled)
        {
            delivery.Add(Form.Row("From", TimeInput(quiet.Start, v => Edit("quiet-start", () => quiet.Start = v))));
            delivery.Add(Form.Row("Until", TimeInput(quiet.End, v => Edit("quiet-end", () => quiet.End = v))));
        }
        delivery.Add(Form.Hint("An alert that is held back shows in the tray tooltip at once, and as a popup afterwards if the battery is still low."));
        delivery.Add(Form.ButtonRow(Form.Button("Show a test alert", () =>
            _alerts.ShowAlert(new Alert("test", "Test", AlertLevel.Warning, AlertDelivery.Normal, "This is what an alert looks like.", DateTimeOffset.UtcNow), alerts.Sound))));
        panel.Children.Add(Form.Card("DELIVERY", [.. delivery]));

        var recent = _controller.GetRecentAlerts();
        panel.Children.Add(Form.Card("RECENT ALERTS", recent.Count == 0
            ? Form.Hint("No alerts since TrayCharge started.")
            : Form.LogBox(string.Join('\n', recent.Select(a =>
                $"{a.Timestamp.ToLocalTime():HH:mm}  {a.Message}{(a.Delivery == AlertDelivery.Subtle ? "  (held back)" : "")}")), 130)));

        panel.Children.Add(Form.Card("HISTORY FILE",
            Form.Hint($"The latest entries of {_controller.HealthLog.FilePath}"),
            Form.LogBox(ReadHistoryRows(), 160)));
        return panel;
    }

    private string ReadHistoryRows()
    {
        try
        {
            return File.Exists(_controller.HealthLog.FilePath)
                ? string.Join('\n', File.ReadLines(_controller.HealthLog.FilePath).TakeLast(HistoryRows))
                : "Nothing recorded yet.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The history cannot be read right now: {ex.Message}";
        }
    }

    private static TimePicker TimeInput(string value, Action<string> onChanged)
    {
        var picker = new TimePicker
        {
            SelectedTime = TimeOnly.TryParse(value, CultureInfo.InvariantCulture, out var time) ? time.ToTimeSpan() : null,
            ClockIdentifier = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "24HourClock" : "12HourClock",
            MinuteIncrement = 5
        };
        picker.SelectedTimeChanged += (_, _) =>
        {
            if (picker.SelectedTime is { } selected) onChanged(selected.ToString(@"hh\:mm", CultureInfo.InvariantCulture));
        };
        return picker;
    }
}
