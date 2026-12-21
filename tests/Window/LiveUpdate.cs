using HamType;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

static class LiveUpdate
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string link, string existing, IntPtr reserved);

    // Use the actual installer and a single TSF document in a separate process.
    // Only the release pointer and changed files need private copies.
    public static void Check(string source, string test)
    {
        // The native test has two independent cold starts: opening the
        // engine and loading the scorer. A generation change opens one broker.
        var generation = TimeSpan.FromSeconds(135);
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
            string[] lines = File.ReadAllLines(Path.Combine(source, "HamType.files"));
            string packaged = lines[0][66..];
            // The real broker must only learn into this test's private profile.
            string words = Path.Combine(root, "Spelling.json");
            WordBook.Save(words, WordBook.Examples);
            int config = Array.FindIndex(lines, l => l[66..] == "HamType.runtimeconfig.json");
            if (config < 0) throw new Exception("Missing runtime configuration");
            for (int i = 0; i < lines.Length; i++)
            {
                string file = lines[i][66..];
                string link = Path.Combine(target, file);
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                if (i == config)
                {
                    var json = JsonNode.Parse(File.ReadAllText(Path.Combine(source, file)))!;
                    json["runtimeOptions"]!["configProperties"]!["HamType.DictionaryPath"] = words;
                    File.WriteAllText(link, json.ToJsonString());
                    lines[i] = $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(link)))}  {file}";
                    continue;
                }
                if (!CreateHardLink(link, Path.Combine(source, file), IntPtr.Zero))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            File.WriteAllLines(manifest, lines);
            using (var native = Process.Start(new ProcessStartInfo(test)
                { UseShellExecute = false, ArgumentList = { Path.Combine(target, "HamTypeHost.dll") } })!)
            {
                if (!native.WaitForExit(generation * 2)) { native.Kill(); native.WaitForExit(); throw new TimeoutException("TSF test"); }
                if (native.ExitCode != 0) throw new Exception("TSF test failed");
            }
            var learned = WordBook.Read(words);
            if (learned.Single(w => w.Reading == "あおい").Forms is not ["青井", "葵"])
                throw new Exception("TSF learned a canceled preview or missed the IME-off commit");
            if (learned.Single(w => w.Reading == "みた").Forms is not ["見た", "みた"])
                throw new Exception("TSF did not learn the corrected word separately from the punctuation");
            WordBook.Save(words, WordBook.Examples);
            string initial = Setup.PrepareInput(target);
            child.Start();
            try
            {
                foreach (string phase in new[] { "composing", "english", "invalid" })
                {
                    string? response;
                    do
                    {
                        response = child.StandardOutput.ReadLineAsync().WaitAsync(generation).GetAwaiter().GetResult();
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
                if (!child.WaitForExit(generation) || child.ExitCode != 0) throw new Exception("Live update test failed");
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
