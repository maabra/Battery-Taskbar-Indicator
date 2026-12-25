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
            Appearance = { TintOpacity = 5.0, FontFamily = "NonExistentFont123", FontOutlineWidth = 5.0 },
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
        Assert.Equal(3.0, cfg.Appearance.FontOutlineWidth);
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

    [Fact]
    public void Migrator_RemapsRemovedStyles_InConfigAndThemeCasing()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(
            """{"schemaVersion":1,"appearance":{"defaultStyle":"Segmented"},"groups":[{"style":"BadgeOutline"}],"Theme":{"DefaultStyle":"Segmented"}}""")!.AsObject();
        ConfigMigrator.Migrate(root);
        Assert.Equal("SolidBar", (string?)root["appearance"]!["defaultStyle"]);
        Assert.Equal("Badge", (string?)root["groups"]![0]!["style"]);
        Assert.Equal("SolidBar", (string?)root["Theme"]!["DefaultStyle"]);
    }

    [Fact]
    public async Task DebouncedSave_CapturesTheConfigAtCallTime_AndFlushWritesIt()
    {
        var paths = _paths;
        var store = new ConfigStore(paths);
        var config = new AppConfig();
        config.General.BasePollMs = 45_000;
        var pending = store.SaveAsync(config, debounceMs: 60_000);
        config.General.BasePollMs = 99_000; // not saved yet

        store.Flush();
        await pending;
        Assert.Equal(45_000, store.Load().Config.General.BasePollMs);

        store.Save(store.Load().Config); // unchanged: must not rotate the backups
        Assert.False(File.Exists(paths.BackupPath(1)));
    }

    [Fact]
    public async Task FailedSave_IsReportedAndRetriedByTheNextFlush()
    {
        var store = new ConfigStore(_paths);
        var failures = new List<string>();
        store.SaveFailed += failures.Add;
        Directory.CreateDirectory(_paths.ConfigTempPath); // a folder in the way of the temp file

        var config = new AppConfig();
        config.General.BasePollMs = 45_000;
        await store.SaveAsync(config, debounceMs: 0);
        Assert.Single(failures);

        Directory.Delete(_paths.ConfigTempPath);
        store.Flush();
        Assert.Equal(45_000, store.Load().Config.General.BasePollMs);
    }

    [Fact]
    public void ProfileImport_RejectsFilesThatAreNotProfiles()
    {
        var file = Path.Combine(_dir, "other.json");
        File.WriteAllText(file, """{"name":"something else"}""");
        var target = new AppConfig { Groups = { new TrayGroup { Name = "Keep" } } };
        Assert.Throws<InvalidDataException>(() => ProfileIO.Import(file, target));
        Assert.Single(target.Groups);
    }

    [Fact]
    public void FullConfigIO_RoundTripsEveryConfigSection()
    {
        var path = Path.Combine(_dir, "full-config.json");
        var source = new AppConfig
        {
            General = { StartWithOS = true, BasePollMs = 45_000 },
            Devices = { ["device-1"] = new DeviceSettings { Alias = "Desk Mouse", Hidden = true, LowThreshold = 15 } },
            Groups = { new TrayGroup { Id = "group-1", Name = "Desk", DeviceIds = ["device-1"] } },
            Appearance = { FontFamily = "Consolas", FontWeight = 500, FontOutlineWidth = 2.25 },
            Alerts = { Sound = false, QuietHours = { Enabled = true, Start = "22:30", End = "06:15" } }
        };

        FullConfigIO.Export(path, source);
        var imported = new AppConfig();
        FullConfigIO.Import(path, imported);

        Assert.True(imported.General.StartWithOS);
        Assert.Equal(45_000, imported.General.BasePollMs);
        Assert.Equal("Desk Mouse", imported.Devices["device-1"].Alias);
        Assert.True(imported.Devices["device-1"].Hidden);
        Assert.Equal(15, imported.Devices["device-1"].LowThreshold);
        Assert.Equal("Desk", Assert.Single(imported.Groups).Name);
        Assert.Equal("Consolas", imported.Appearance.FontFamily);
        Assert.Equal(2.25, imported.Appearance.FontOutlineWidth);
        Assert.False(imported.Alerts.Sound);
        Assert.Equal("22:30", imported.Alerts.QuietHours.Start);
        Assert.Equal("06:15", imported.Alerts.QuietHours.End);
    }

    [Fact]
    public void FullConfigIO_RejectsFutureSchemaWithoutChangingTarget()
    {
        var path = Path.Combine(_dir, "future-config.json");
        File.WriteAllText(path, """{"schemaVersion":999,"general":{"basePollMs":60000}}""");
        var target = new AppConfig();

        Assert.Throws<InvalidDataException>(() => FullConfigIO.Import(path, target));
        Assert.Equal(30_000, target.General.BasePollMs);
    }
}
