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
    const string Profile = "0x0411:{30EEBBF2-C632-4FD5-95D4-6D35957A0E2D}{21D17ED5-715B-455E-8567-C976F0553476}";
    const string ComKey = @"SOFTWARE\Classes\CLSID\{30EEBBF2-C632-4FD5-95D4-6D35957A0E2D}\InprocServer32";
    static readonly string Target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HamType");
    static readonly string Tip = Path.Combine(Target, "HamTypeTip.dll");
    const string Manifest = "HamType.files";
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

    static void Register(bool install)
    {
        using var process = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "regsvr32.exe"),
            $"{(install ? "" : "/u ")} /s \"{Tip}\"") { UseShellExecute = false })!;
        process.WaitForExit();
        using var key = Registry.LocalMachine.OpenSubKey(ComKey);
        if (process.ExitCode != 0 || install != string.Equals(key?.GetValue("") as string, Tip, StringComparison.OrdinalIgnoreCase))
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

    // Explorer and other text hosts can keep a mapped TIP until they exit. Rename
    // changed files on the same volume instead of unregistering the active profile.
    internal static void Update(string target, string staging, Action register)
    {
        CheckTree(target);
        var names = StringComparer.OrdinalIgnoreCase;
        var installed = Files(target).ToDictionary(f => f.Name, f => f.Hash, names);
        var next = Files(staging).ToDictionary(f => f.Name, f => f.Hash, names);
        if (!installed.ContainsKey("HamTypeTip.dll") || !installed.ContainsKey("HamType.exe"))
            throw new InvalidDataException(Manifest);
        foreach (var (name, hash) in installed)
            if (Hash(Path.Combine(target, name)) != hash)
                throw new InvalidDataException($"インストール後に変更されたファイルがあります：{name}");

        string suffix = "." + Guid.NewGuid().ToString("N") + ".old";
        var saved = new Stack<string>();
        var placed = new Stack<string>();
        bool registering = false;
        try
        {
            foreach (string name in installed.Keys.Union(next.Keys, names).Append(Manifest))
            {
                if (installed.TryGetValue(name, out var old) && next.GetValueOrDefault(name) == old) continue;
                string path = Path.Combine(target, name);
                if (old != null || name == Manifest)
                {
                    File.Move(path, path + suffix);
                    saved.Push(path);
                }
                if (!next.ContainsKey(name) && name != Manifest) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Move(Path.Combine(staging, name), path);
                placed.Push(path);
            }
            registering = true;
            register();
        }
        catch
        {
            foreach (string path in placed) File.Move(path, Path.Combine(staging, Path.GetRelativePath(target, path)));
            foreach (string path in saved) File.Move(path + suffix, path);
            if (registering) register(); // restore the previous DLL's profile and icon
            throw;
        }
        DeleteFiles(target, saved.Select(path => path + suffix), DeleteOnReboot);
    }

    static void Install()
    {
        using var prior = Registry.LocalMachine.OpenSubKey(ComKey);
        bool update = Directory.Exists(Target) && File.Exists(Path.Combine(Target, Manifest)) &&
            string.Equals(prior?.GetValue("") as string, Tip, StringComparison.OrdinalIgnoreCase);
        if (!update && (Directory.Exists(Target) || File.Exists(Target) || prior != null))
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
            foreach (string relative in new[] { "HamType.exe", "HamType.dll", "HamType.Engine.dll", "HamType.ico",
                         "HamTypeTip.dll", @"models\mmbert.onnx", @"models\mmbert.bpe" })
                if (!File.Exists(Path.Combine(staging, relative))) throw new FileNotFoundException(relative);
            if (update) { Update(Target, staging, () => Register(true)); return; }
            Directory.Move(staging, Target);
            try { Register(true); }
            catch
            {
                try { Register(false); } catch (InvalidOperationException) { }
                using var remaining = Registry.LocalMachine.OpenSubKey(ComKey);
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
        using var key = Registry.LocalMachine.OpenSubKey(ComKey);
        if (!string.Equals(key?.GetValue("") as string, Tip, StringComparison.OrdinalIgnoreCase) || !File.Exists(Tip))
            throw new InvalidOperationException("この HamType の登録は見つかりません。");
        Remove(Target, () => Register(false), DeleteOnReboot);
    }

    public static int Run(string action)
    {
        try
        {
            if (action == "--register") { Install(); return 0; }
            if (action == "--unregister") { Uninstall(); return 0; }
            bool add = action == "--install";
            if (!add && string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("配布フォルダの Uninstall.cmd を実行してください。");
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, add ? "--register" : "--unregister")
                { UseShellExecute = true, Verb = "runas" })!;
            process.WaitForExit();
            if (process.ExitCode != 0) return process.ExitCode;
            StartMenu(add);
            if (!InstallLayoutOrTip(Profile, add ? 0u : 1u) && add)
                throw new InvalidOperationException("登録済みです。Windows の日本語キーボードに HamType を追加してください。");
            string status = add ? "Win + Space で HamType を選べます。" : "HamType の登録を解除しました。";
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
