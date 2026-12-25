using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;

namespace TrayCharge.App;

public sealed partial class SettingsWindow
{
    private static readonly FilePickerFileType JsonFiles = new("JSON file") { Patterns = ["*.json"] };

    private Control BuildGeneralTab()
    {
        var g = _controller.Config.General;
        var panel = new StackPanel { Spacing = 14 };

        var autostart = Form.Toggle(OperatingSystem.IsWindows() ? "Start with Windows" : "Start when I log in", g.StartWithOS, v => Edit("autostart", () => g.StartWithOS = v));
        autostart.IsEnabled = OperatingSystem.IsWindows() || StartupManager.IsSupported;
        panel.Children.Add(Form.Card("START",
            autostart,
            Form.Toggle("Start in the tray without this window", g.StartMinimized, v => Edit("minimized", () => g.StartMinimized = v)),
            Form.Hint("Starting TrayCharge again while it runs brings this window back.")));

        var hasHeadsetControl = _controller.DeviceManager.Providers.OfType<HeadsetControlProvider>().Any(p => p.IsSupported);
        panel.Children.Add(Form.Card("DEVICES",
            Form.Slider("Check batteries every", 5, 300, 5, g.BasePollMs / 1000.0, v => v < 60 ? $"{v:0} s" : $"{v / 60:0.##} min", v => Edit("poll", () => g.BasePollMs = (int)v * 1000)),
            Form.Slider("Keep listing a device after it disconnects", 0, 120, 5, g.StaleGraceMinutes, v => $"{v:0} min", v => Edit("grace", () => g.StaleGraceMinutes = (int)v)),
            Form.Toggle("Show demo devices", g.DemoDevices, v => Edit("demo", () => g.DemoDevices = v)),
            Form.Hint(hasHeadsetControl
                ? "HeadsetControl is installed, so the gaming headsets it supports are read as well."
                : "Install HeadsetControl to read more gaming headsets. TrayCharge finds it by itself.")));

        panel.Children.Add(Form.Card("SETTINGS FILE",
            Form.Hint($"{(_controller.Paths.IsPortable ? "Portable mode, stored in" : "Stored in")} {_controller.Paths.RootDir}"),
            Form.ButtonRow(
                Form.Button("Open folder", OpenConfigFolder),
                Form.Button("Export all settings…", () => ExportAsync("Export all settings", "traycharge-config.json", file => FullConfigIO.Export(file, _controller.Config))),
                Form.Button("Import all settings…", () => ImportAsync("Import all settings", (file, config) => FullConfigIO.Import(file, config))),
                Form.Button("Reset look, alerts and groups", ResetToDefaults))));

        var repairs = _controller.GetRepairMessages();
        panel.Children.Add(Form.Card("AUTOMATIC REPAIRS", repairs.Count == 0
            ? Form.Hint("Nothing had to be repaired.")
            : Form.LogBox(string.Join('\n', repairs.Reverse()), 100)));

        var log = string.Join('\n', _controller.Log.Snapshot().Reverse());
        panel.Children.Add(Form.Card("DIAGNOSTICS",
            Form.LogBox(log, 220),
            Form.ButtonRow(Form.Button("Copy", async () =>
            {
                if (Clipboard is null) return;
                await Clipboard.SetTextAsync($"TrayCharge {CommandLine.Version} on {Environment.OSVersion}\n{log}");
                ShowStatus("Copied the diagnostics.");
            }))));
        panel.Children.Add(Form.Hint($"TrayCharge {CommandLine.Version}"));
        return panel;
    }

    private void ResetToDefaults()
    {
        Edit("reset", () =>
        {
            var config = _controller.Config;
            config.Appearance = new AppearanceConfig();
            config.Alerts = new AlertsConfig();
            config.Groups = [];
        });
        RefreshAll();
        ShowStatus("Reset to the defaults. Undo brings your settings back.");
    }

    private void OpenConfigFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_controller.Paths.RootDir) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowStatus($"The folder could not be opened: {ex.Message}", isError: true);
        }
    }

    // ---------- files ----------

    private async Task ExportAsync(string title, string suggestedName, Action<string> export)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                DefaultExtension = "json",
                FileTypeChoices = [JsonFiles]
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            export(path);
            ShowStatus($"Exported to {Path.GetFileName(path)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus($"Export failed: {ex.Message}", isError: true);
        }
    }

    private async Task ImportAsync(string title, Func<string, AppConfig, List<string>> import)
    {
        if (await PickFileAsync(title, JsonFiles) is not { } path) return;
        _lastEdit = null;
        if (_controller.TryImport(config => import(path, config)) is { } error)
        {
            ShowStatus($"Import failed, nothing was changed: {error}", isError: true);
            return;
        }
        RefreshAll();
        ShowStatus($"Imported {Path.GetFileName(path)}. Undo brings your settings back.");
    }

    private async Task<string?> PickFileAsync(string title, FilePickerFileType type)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = [type] });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
