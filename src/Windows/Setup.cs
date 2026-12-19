using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;

namespace HamType;

// Only the machine-wide TSF registration runs elevated. Enabling the layout is per user.
internal static class Setup
{
    const string Service = "{E17E1B94-B8F0-46A7-BE60-430B037F06BB}";
    const string LegacyService = "{30EEBBF2-C632-4FD5-95D4-6D35957A0E2D}";
    const string Profile = "0x0411:" + Service + "{37C551A1-6098-4693-971A-236630BDD0C6}";
    const string LegacyProfile = "0x0411:" + LegacyService + "{21D17ED5-715B-455E-8567-C976F0553476}";
    static readonly string Target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HamType");
    const string Host = "HamTypeHost.dll", Legacy = "HamTypeTip.dll";
    const string Manifest = "HamType.files";
    const uint UninstallProfile = 1, DefaultProfile = 2;
    [DllImport("input.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool InstallLayoutOrTip(string profile, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string path, string? destination, uint flags);

    public static bool Handles(string argument) => argument is "--install" or "--uninstall" or "--register" or "--unregister";

    static void StartMenu(bool install)
    {
        string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "HamType.lnk");
        string target = Path.Combine(Target, "HamType.exe");
        if (!install && !File.Exists(link)) return;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic shortcut = shell.CreateShortcut(link);
        string current = shortcut.TargetPath;
        if (File.Exists(link) && !string.Equals(current, target, StringComparison.OrdinalIgnoreCase)
            && !(install && string.Equals(current, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))) return;
        if (!install) { File.Delete(link); return; }
        shortcut.TargetPath = target;
        shortcut.WorkingDirectory = Target;
        shortcut.IconLocation = target + ",0";
        shortcut.Save();
    }

    static string ComKey(string file) => $@"SOFTWARE\Classes\CLSID\{(file == Host ? Service : LegacyService)}\InprocServer32";

    // Windows 11 stores the user's input IDs without the API's 0x prefix.
    static bool Listed(string profile)
    {
        using var language = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile\ja");
        return language?.GetValue(profile[2..]) is int;
    }

    static bool LegacyDefault()
    {
        using var user = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
        return string.Equals(user?.GetValue("InputMethodOverride") as string, LegacyProfile[2..],
            StringComparison.OrdinalIgnoreCase);
    }

    static void RetireProfile(string profile, bool migrate)
    {
        InstallLayoutOrTip(profile, UninstallProfile);
        if (!Listed(profile)) return;

        // Windows 11 can keep an orphan in the user's language list after the
        // machine-wide COM class is gone. Use the inbox International module
        // as the installing user, preserving every other IME and its order.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", $$"""
                $ErrorActionPreference = 'Stop'
                Import-Module (Join-Path $PSHOME 'Modules\International\International.psd1')
                $old = '{{profile[2..]}}'
                $new = '{{(migrate ? Profile[2..] : "")}}'
                $languages = Get-WinUserLanguageList
                foreach ($language in $languages) {
                    $tips = $language.InputMethodTips
                    if (!$tips.Contains($old)) { continue }
                    if ($new) {
                        if (!$tips.Remove($new)) { exit 1 }
                        $tips[$tips.IndexOf($old)] = $new
                    } else { [void]$tips.Remove($old) }
                    Set-WinUserLanguageList -LanguageList $languages -Force
                    break
                }
                """ }
        };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        if (process.ExitCode != 0 || Listed(profile) || (migrate && !Listed(Profile)))
            throw new InvalidOperationException("Windows の日本語キーボード一覧を更新できませんでした。");
    }

    static string? InstalledHost()
    {
        string? found = null;
        foreach (string file in new[] { Host, Legacy })
        {
            using var key = Registry.LocalMachine.OpenSubKey(ComKey(file));
            if (key == null) continue;
            if (found != null || !string.Equals(key.GetValue("") as string, Path.Combine(Target, file), StringComparison.OrdinalIgnoreCase)
                || !File.Exists(Path.Combine(Target, file)) || !Files(Target).Any(f => f.Name == file))
                throw new InvalidOperationException("既存のフォルダと HamType の登録が一致しません。");
            found = file;
        }
        return found;
    }

    static void Register(string file, bool install)
    {
        string tip = Path.Combine(Target, file);
        using var process = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "regsvr32.exe"),
            $"{(install ? "" : "/u ")} /s \"{tip}\"") { UseShellExecute = false })!;
        process.WaitForExit();
        using var key = Registry.LocalMachine.OpenSubKey(ComKey(file));
        if (process.ExitCode != 0 || install != string.Equals(key?.GetValue("") as string, tip, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Windows の入力方式を{(install ? "登録" : "解除")}できませんでした。");
    }

    static IEnumerable<(string Name, string Hash)> Files(string root)
    {
        foreach (string line in File.ReadLines(Path.Combine(root, Manifest)))
        {
            if (line.Length < 67) throw new InvalidDataException(Manifest);
            string name = line[66..];
            if (line[64..66] != "  " || Path.IsPathRooted(name) || name.Equals(Manifest, StringComparison.OrdinalIgnoreCase) ||
                name.Contains(':') || name.Contains('/') || name.Split('\\').Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ')))
                throw new InvalidDataException(Manifest);
            yield return (name, line[..64]);
        }
    }

    static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static void CheckTree(string target)
    {
        if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0 ||
            Directory.EnumerateFileSystemEntries(target, "*", SearchOption.AllDirectories)
                .Any(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0))
            throw new InvalidDataException(target);
    }

    static void DeleteOnReboot(string path)
    {
        const uint DelayUntilReboot = 4;
        if (!MoveFileEx(path, null, DelayUntilReboot))
            throw new IOException($"使用中の旧ファイルを削除できませんでした：{path}");
    }

    // A mapped DLL can survive both an update and an uninstall. Leave it outside
    // the install directory so that a reinstall need not wait for a reboot.
    static void DeleteFiles(string target, IEnumerable<string> paths, Action<string> deleteOnReboot)
    {
        string pending = target + "." + Guid.NewGuid().ToString("N") + ".old";
        foreach (string path in paths)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Directory.CreateDirectory(pending);
                string old = Path.Combine(pending, Guid.NewGuid().ToString("N"));
                File.Move(path, old);
                deleteOnReboot(old);
            }
        }
        if (Directory.Exists(pending)) deleteOnReboot(pending);
    }

    // Leave the previous input module reachable while its manifest is current.
    // During migration Windows may activate the new host inside Register, so
    // it needs a complete manifest before we enable it.
    internal static void Update(string target, string staging, Action<string, bool> register, Action<string>? defer = null)
    {
        CheckTree(target);
        var names = StringComparer.OrdinalIgnoreCase;
        var installed = Files(target).ToDictionary(f => f.Name, f => f.Hash, names);
        var next = Files(staging).ToDictionary(f => f.Name, f => f.Hash, names);
        string previous = installed.ContainsKey(Host) ? Host : Legacy;
        if (!installed.ContainsKey(previous) || !installed.ContainsKey("HamType.exe") ||
            !next.ContainsKey(Host) || !next.ContainsKey("HamType.exe"))
            throw new InvalidDataException(Manifest);
        foreach (var (name, hash) in installed)
            if (Hash(Path.Combine(target, name)) != hash)
                throw new InvalidDataException($"インストール後に変更されたファイルがあります：{name}");

        string suffix = "." + Guid.NewGuid().ToString("N") + ".old";
        string marker = Path.Combine(staging, Manifest), current = Path.Combine(target, Manifest);
        string? backup = previous == Legacy ? marker + suffix : null;
        var saved = new Stack<string>();
        var placed = new Stack<string>();
        bool registering = false, retiring = false;
        try
        {
            foreach (var (name, hash) in next)
            {
                if (installed.TryGetValue(name, out var old) && hash == old) continue;
                string path = Path.Combine(target, name);
                if (old != null)
                {
                    File.Move(path, path + suffix);
                    saved.Push(path);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Move(Path.Combine(staging, name), path);
                placed.Push(path);
            }
            File.SetLastWriteTimeUtc(marker, DateTime.UtcNow);
            File.Replace(marker, current, backup);
            // Only the migration from the monolithic TIP needs a new Windows
            // identity. Re-registering a running host could end a composition.
            if (previous == Legacy)
            {
                registering = true;
                register(Host, true);
                retiring = true;
                register(Legacy, false);
            }
        }
        catch
        {
            try
            {
                try { if (retiring) register(Legacy, true); }
                finally { if (registering) register(Host, false); }
            }
            finally
            {
                if (registering) File.Replace(backup!, current, marker);
                foreach (string path in placed) File.Move(path, Path.Combine(staging, Path.GetRelativePath(target, path)));
                foreach (string path in saved) File.Move(path + suffix, path);
            }
            throw;
        }
        var removed = installed.Keys.Except(next.Keys, names).Select(name => Path.Combine(target, name));
        DeleteFiles(target, saved.Select(path => path + suffix).Concat(removed), defer ?? DeleteOnReboot);
    }

    static void CheckExports(string path, params string[] names)
    {
        nint module = NativeLibrary.Load(path, typeof(Setup).Assembly, DllImportSearchPath.System32);
        try { foreach (string name in names) NativeLibrary.GetExport(module, name); }
        finally { NativeLibrary.Free(module); }
    }

    // Reinstalling the same ZIP must not reconnect to a still-running broker
    // whose EXE Windows has already moved aside. Give each deployment a unique
    // input filename and pipe identity. The verified DLL bytes stay identical.
    internal static string PrepareInput(string staging)
    {
        string path = Path.Combine(staging, Manifest);
        string[] lines = File.ReadAllLines(path);
        if (lines.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(lines[0],
                @"\A[0-9A-F]{64}  HamTypeInput\.[0-9A-F]{32}\.dll\z"))
            throw new InvalidDataException(Manifest);
        string name = $"HamTypeInput.{Guid.NewGuid().ToString("N").ToUpperInvariant()}.dll";
        File.Move(Path.Combine(staging, lines[0][66..]), Path.Combine(staging, name));
        lines[0] = lines[0][..66] + name;
        File.WriteAllLines(path, lines); // UTF-8 without BOM for the native host
        return name;
    }

    static void Install()
    {
        bool update = InstalledHost() != null;
        if (!update && (Directory.Exists(Target) || File.Exists(Target)))
            throw new InvalidOperationException("既存のフォルダと HamType の登録が一致しません。");
        var source = AppContext.BaseDirectory;
        var staging = Target + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(staging);
            File.Copy(Path.Combine(source, Manifest), Path.Combine(staging, Manifest));
            foreach (var (name, hash) in Files(staging))
            {
                string dest = Path.Combine(staging, name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Path.Combine(source, name), dest);
                if (Hash(dest) != hash) throw new InvalidDataException(name);
            }
            string input = PrepareInput(staging);
            foreach (string relative in new[] { "HamType.exe", "HamType.dll", "HamType.Engine.dll", "Hamster.Spelling.dll", "HamType.ico",
                         Host, @"models\mmbert.onnx", @"models\mmbert.bpe" })
                if (!File.Exists(Path.Combine(staging, relative))) throw new FileNotFoundException(relative);
            CheckExports(Path.Combine(staging, Host), "DllGetClassObject", "DllRegisterServer", "DllUnregisterServer");
            CheckExports(Path.Combine(staging, input), "HamTypeCreateInputV1", "HamTypeCanUnload");
            if (update) { Update(Target, staging, Register); return; }
            Directory.Move(staging, Target);
            try { Register(Host, true); }
            catch
            {
                try { Register(Host, false); } catch (InvalidOperationException) { }
                using var remaining = Registry.LocalMachine.OpenSubKey(ComKey(Host));
                if (remaining == null) Directory.Delete(Target, true);
                throw;
            }
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    // Verify the manifest before unregistering. Keep modified files and unrelated folders in place.
    internal static void Remove(string target, Action unregister, Action<string> deleteOnReboot)
    {
        CheckTree(target);
        List<string> files = [];
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target };
        foreach (var (name, hash) in Files(target))
        {
            string path = Path.Combine(target, name);
            for (var dir = Path.GetDirectoryName(name); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                folders.Add(Path.Combine(target, dir));
            if (File.Exists(path) && Hash(path) == hash) files.Add(path);
        }
        unregister();
        DeleteFiles(target, files, deleteOnReboot);
        File.Delete(Path.Combine(target, Manifest));
        foreach (string dir in folders.OrderByDescending(p => p.Length))
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }

    static void Uninstall()
    {
        string file = InstalledHost() ?? throw new InvalidOperationException("この HamType の登録は見つかりません。");
        Remove(Target, () => Register(file, false), DeleteOnReboot);
    }

    public static int Run(string action)
    {
        try
        {
            if (action == "--register") { Install(); return 0; }
            if (action == "--unregister") { Uninstall(); return 0; }
            bool add = action == "--install";
            string? previous = InstalledHost();
            bool enable = add && (previous != Host || !Listed(Profile));
            bool keepDefault = enable && previous == Legacy && LegacyDefault();
            if (!add && string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("配布フォルダの Uninstall.cmd を実行してください。");
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, add ? "--register" : "--unregister")
                { UseShellExecute = true, Verb = "runas" })!;
            process.WaitForExit();
            if (process.ExitCode != 0) return process.ExitCode;
            if (enable && !InstallLayoutOrTip(Profile, keepDefault ? DefaultProfile : 0))
                throw new InvalidOperationException("登録済みです。Windows の日本語キーボードに HamType を追加してください。");
            if (previous == Legacy || Listed(LegacyProfile)) RetireProfile(LegacyProfile, add);
            if (!add && previous == Host) RetireProfile(Profile, false);
            StartMenu(add);
            string status = !add ? "HamType の登録を解除しました。" : previous == Legacy
                ? "Win + Space で HamType を選び直してください。"
                : enable ? "Win + Space で HamType を選べます。" : "HamType を更新しました。";
            if (!add && Directory.Exists(Target)) status += $"\n残っているファイルの場所：{Target}";
            MessageBox.Show(status, "HamType");
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "HamType", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
