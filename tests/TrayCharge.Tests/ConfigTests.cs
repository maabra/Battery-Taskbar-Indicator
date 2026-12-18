using System.Text.Json.Nodes;
using TrayCharge.Core.Config;

namespace TrayCharge.Tests;

public sealed class ConfigTests : IDisposable
{
    private readonly string _dir;
    private readonly AppPaths _paths;

    public ConfigTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "TrayChargeTests_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        _paths = new AppPaths(_dir, isPortable: true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void AtomicSave_NoTempFileLeft_AndRotatesBackups()
    {
        var store = new ConfigStore(_paths);
        for (var i = 1; i <= 4; i++)
        {
            var cfg = new AppConfig { General = { BasePollMs = i * 10_000 } };
            store.Save(cfg);
        }

        Assert.False(File.Exists(_paths.ConfigTempPath));
        Assert.True(File.Exists(_paths.ConfigPath));
        Assert.True(File.Exists(_paths.BackupPath(1)));
        Assert.True(File.Exists(_paths.BackupPath(2)));
        Assert.True(File.Exists(_paths.BackupPath(3)));

        Assert.Contains("40000", File.ReadAllText(_paths.ConfigPath));
        Assert.Contains("30000", File.ReadAllText(_paths.BackupPath(1)));
        Assert.Contains("20000", File.ReadAllText(_paths.BackupPath(2)));
        Assert.Contains("10000", File.ReadAllText(_paths.BackupPath(3)));
    }

    [Fact]
    public void Load_CorruptPrimary_RollsBackToBak1_AndPreservesCorruptFile()
    {
        var store = new ConfigStore(_paths);
        store.Save(new AppConfig { General = { BasePollMs = 15_000 } });
        store.Save(new AppConfig { General = { BasePollMs = 25_000 } });

        File.WriteAllText(_paths.ConfigPath, "{ not valid json !!!");

        var result = store.Load();
        Assert.True(result.RolledBack);
        Assert.Equal(15_000, result.Config.General.BasePollMs);
        Assert.NotNull(result.PreservedCorruptPath);
        Assert.True(File.Exists(result.PreservedCorruptPath));
    }

    [Fact]
    public void Load_AllCorrupt_LoadsDefaultsWithoutThrowing()
    {
        var store = new ConfigStore(_paths);
        _paths.EnsureDirectories();
        File.WriteAllText(_paths.ConfigPath, "garbage");
        File.WriteAllText(_paths.BackupPath(1), "garbage");
        File.WriteAllText(_paths.BackupPath(2), "garbage");
        File.WriteAllText(_paths.BackupPath(3), "garbage");

        var result = store.Load();
        Assert.Equal("defaults", result.SourceFile);
        Assert.Equal(AppConfig.CurrentSchemaVersion, result.Config.SchemaVersion);
    }

    [Fact]
    public void Repairer_ClampsValues_RemovesOrphans_RevertsIconAndFont_ReordersThresholds()
    {
        var cfg = new AppConfig
        {
            General = { BasePollMs = 1 },
            Appearance = { TintOpacity = 5.0, FontFamily = "NonExistentFont123" },
            Alerts = { Warning = 10, Critical = 20, Emergency = 30 },
            Devices =
            {
                ["dev1"] = new DeviceSettings { Alias = "Gamepad", CustomIconPath = "C:\\missing\\icon.png" }
            },
            Groups =
            {
                new TrayGroup { Name = "Main", DeviceIds = ["dev1", "orphan", "dev1"] },
                new TrayGroup { Name = "Empty", DeviceIds = ["orphan"] }
            }
        };

        var known = new HashSet<string> { "dev1" };
        var msgs = ConfigRepairer.Repair(
            cfg,
            fileExists: _ => false,
            fontExists: f => f == "Inter",
            knownDeviceIds: known);

        Assert.Equal(1.0, cfg.Appearance.TintOpacity);
        Assert.Equal(ConfigRepairer.MinPollMs, cfg.General.BasePollMs);
        Assert.Equal("Inter", cfg.Appearance.FontFamily);
        Assert.Null(cfg.Devices["dev1"].CustomIconPath);
        Assert.True(cfg.Alerts.Warning > cfg.Alerts.Critical && cfg.Alerts.Critical > cfg.Alerts.Emergency);
        Assert.Single(cfg.Groups);
        Assert.Equal(["dev1"], cfg.Groups[0].DeviceIds);
        Assert.Contains(msgs, m => m.Contains("missing icon for 'Gamepad'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(msgs, m => m.Contains("missing font", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(msgs, m => m.Contains("orphaned", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Migrator_V0ToV1_AddsSchemaVersionAndSections()
    {
        var v0 = JsonNode.Parse("""{ "general": { "basePollMs": 12000 } }""")!.AsObject();
        var msgs = ConfigMigrator.Migrate(v0);

        Assert.Equal(1, v0["schemaVersion"]!.GetValue<int>());
        Assert.NotNull(v0["appearance"]);
        Assert.NotNull(v0["alerts"]);
        Assert.NotNull(v0["groups"]);
        Assert.NotNull(v0["devices"]);
        Assert.NotEmpty(msgs);
    }
}
