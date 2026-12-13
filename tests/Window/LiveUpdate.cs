using HamType;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

static class LiveUpdate
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string link, string existing, IntPtr reserved);

    // Use the actual installer and a single TSF document in a separate process.
    // Only the release pointer and changed files need private copies.
    public static void Check(string source, string test)
    {
        string root = Path.Combine(source, $"test-{Guid.NewGuid():N}");
        string target = Directory.CreateDirectory(Path.Combine(root, "installed")).FullName;
        string stage = Directory.CreateDirectory(Path.Combine(root, "staging")).FullName;
        string manifest = Path.Combine(target, "HamType.files");
        using var child = new Process { StartInfo = new(test)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            ArgumentList = { Path.Combine(target, "HamTypeHost.dll"), "--update" }
        }};
        try
        {
            File.Copy(Path.Combine(source, "HamType.files"), manifest);
            string[] lines = File.ReadAllLines(manifest);
            string packaged = lines[0][66..];
            foreach (string line in lines)
            {
                string file = line[66..];
                string link = Path.Combine(target, file);
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                if (!CreateHardLink(link, Path.Combine(source, file), IntPtr.Zero))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            string initial = Setup.PrepareInput(target);
            child.Start();
            try
            {
                foreach (string phase in new[] { "composing", "english", "invalid" })
                {
                    string? response;
                    do
                    {
                        response = child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                        if (response == null) throw new Exception($"TSF exited before {phase}");
                    } while (!response.StartsWith("update:"));
                    if (response != $"update:{phase}") throw new Exception(response);

                    string next;
                    if (phase == "invalid")
                    {
                        // An unavailable implementation must not take down the active input service.
                        next = packaged;
                        File.WriteAllText(manifest, lines[0] + "\n");
                    }
                    else
                    {
                        // Use exactly the same distribution twice, like a clean reinstall.
                        File.Copy(Path.Combine(source, packaged), Path.Combine(stage, packaged));
                        File.WriteAllLines(Path.Combine(stage, "HamType.files"), lines);
                        next = Setup.PrepareInput(stage);
                        void Install() => Setup.Update(target, stage,
                            (_, _) => throw new Exception("Re-registered running host"), _ => { });
                        if (phase == "composing")
                        {
                            // Block publication after the new DLL has been placed, then
                            // retry from the same staging area while the document is live.
                            using var held = File.OpenRead(manifest);
                            try { Install(); throw new Exception("Published despite locked manifest"); }
                            catch (IOException) { }
                            if (File.ReadLines(manifest).First()[66..] != initial || File.Exists(Path.Combine(target, next)) ||
                                !File.Exists(Path.Combine(stage, next))) throw new Exception("Failed to roll back live update");
                        }
                        Install();
                    }
                    child.StandardInput.WriteLine(next);
                }
                if (!child.WaitForExit(15000) || child.ExitCode != 0) throw new Exception("Live update test failed");
                Console.WriteLine("PASS: two updates in one TSF document, pending choice, English mode and missing module");
            }
            finally
            {
                child.StandardInput.Close();
                if (!child.WaitForExit(4000)) { child.Kill(); child.WaitForExit(); }
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
