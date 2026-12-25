using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: CreateDownloads <published-runtime-folders> <output-folder>");
    return 2;
}

var sourceRoot = Path.GetFullPath(args[0]);
var outputRoot = Path.GetFullPath(args[1]);
Directory.CreateDirectory(outputRoot);

PackageWindows();
PackageLinux();
PackageMac("osx-arm64");
PackageMac("osx-x64");
Console.WriteLine($"Created platform downloads in {outputRoot}");
return 0;

void PackageWindows()
{
    var rid = "win-x64";
    var source = GetRuntimeDirectory(rid);
    File.WriteAllText(Path.Combine(source, "START-HERE.txt"),
        "TrayCharge for Windows\r\n\r\nExtract this folder, then double-click TrayCharge.App.exe. Settings are stored in your Windows user profile.\r\n");
    var path = Path.Combine(outputRoot, $"TrayCharge-{rid}.zip");
    if (File.Exists(path)) File.Delete(path);
    ZipFile.CreateFromDirectory(source, path, CompressionLevel.Optimal, includeBaseDirectory: false);
    Console.WriteLine(path);
}

void PackageLinux()
{
    var rid = "linux-x64";
    var source = GetRuntimeDirectory(rid);
    File.WriteAllText(Path.Combine(source, "START-HERE.txt"),
        "TrayCharge for Linux\n\nExtract this archive and run ./TrayCharge.App from a desktop session with system tray support. Settings are stored in your user profile.\n\n70-traycharge.rules lets TrayCharge read the battery of some wireless receivers. The file explains how to install it.\n");
    // Run from the repository root, like the other packaging steps.
    var rules = Path.Combine("packaging", "linux", "70-traycharge.rules");
    if (File.Exists(rules)) File.Copy(rules, Path.Combine(source, "70-traycharge.rules"), overwrite: true);
    else Console.Error.WriteLine($"{rules} not found; the Linux download will not contain it.");
    var path = Path.Combine(outputRoot, $"TrayCharge-{rid}.tar.gz");
    if (File.Exists(path)) File.Delete(path);
    using var file = File.Create(path);
    using var gzip = new GZipStream(file, CompressionLevel.SmallestSize);
    using var tar = new TarWriter(gzip, TarEntryFormat.Pax);
    AddDirectoryContents(tar, source, "", includeExecutableMode: true);
    Console.WriteLine(path);
}

void PackageMac(string rid)
{
    var source = GetRuntimeDirectory(rid);
    var bundle = Path.Combine(outputRoot, $"TrayCharge-{rid}", "TrayCharge.app");
    var macOS = Path.Combine(bundle, "Contents", "MacOS");
    Directory.CreateDirectory(macOS);
    CopyDirectory(source, macOS);
    File.WriteAllText(Path.Combine(macOS, "START-HERE.txt"),
        "TrayCharge for macOS\n\nMove TrayCharge.app to Applications and open it. This preview is not signed or notarized, so macOS may ask you to confirm the first launch.\n");
    File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
          <key>CFBundleName</key><string>TrayCharge</string>
          <key>CFBundleDisplayName</key><string>TrayCharge</string>
          <key>CFBundleIdentifier</key><string>com.traycharge.app</string>
          <key>CFBundlePackageType</key><string>APPL</string>
          <key>CFBundleExecutable</key><string>TrayCharge.App</string>
          <key>CFBundleVersion</key><string>1</string>
          <key>LSUIElement</key><true/>
        </dict></plist>
        """, new UTF8Encoding(false));

    var path = Path.Combine(outputRoot, $"TrayCharge-{rid}.tar.gz");
    if (File.Exists(path)) File.Delete(path);
    var oldZip = Path.Combine(outputRoot, $"TrayCharge-{rid}.zip");
    if (File.Exists(oldZip)) File.Delete(oldZip);
    using (var file = File.Create(path))
    using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize))
    using (var tar = new TarWriter(gzip, TarEntryFormat.Pax))
    {
        const UnixFileMode directoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                           UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                           UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "TrayCharge.app/") { Mode = directoryMode });
        AddDirectoryContents(tar, bundle, "TrayCharge.app", includeExecutableMode: true);
    }
    Console.WriteLine(path);
}

string GetRuntimeDirectory(string rid)
{
    var path = Path.Combine(sourceRoot, rid);
    if (!File.Exists(Path.Combine(path, rid.StartsWith("win", StringComparison.Ordinal) ? "TrayCharge.App.exe" : "TrayCharge.App")))
        throw new FileNotFoundException($"Published executable not found for {rid}", path);
    return path;
}

void AddDirectoryContents(TarWriter writer, string current, string prefix, bool includeExecutableMode)
{
    const UnixFileMode directoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                       UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                       UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
    const UnixFileMode fileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite |
                                  UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    foreach (var directory in Directory.GetDirectories(current).OrderBy(x => x, StringComparer.Ordinal))
    {
        var name = Join(prefix, Path.GetFileName(directory));
        writer.WriteEntry(new PaxTarEntry(TarEntryType.Directory, name + "/") { Mode = directoryMode });
        AddDirectoryContents(writer, directory, name, includeExecutableMode);
    }
    foreach (var path in Directory.GetFiles(current).OrderBy(x => x, StringComparer.Ordinal))
    {
        var name = Join(prefix, Path.GetFileName(path));
        var isExecutable = includeExecutableMode && Path.GetFileName(path) == "TrayCharge.App";
        using var data = File.OpenRead(path);
        var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
        {
            Mode = isExecutable ? directoryMode : fileMode,
            DataStream = data
        };
        writer.WriteEntry(entry);
    }
}

void CopyDirectory(string source, string destination)
{
    foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
    foreach (var path in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(destination, Path.GetRelativePath(source, path));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(path, target, overwrite: true);
    }
}

static string Join(string prefix, string name) => string.IsNullOrEmpty(prefix) ? name : $"{prefix}/{name}";
