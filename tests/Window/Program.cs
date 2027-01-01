using HamType;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

static class TestWindow
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetKeyboardState(byte[] state);

    // A routed key must not inherit modifiers held on the desktop.
    sealed class TestKeyboard() : KeyboardDevice(InputManager.Current)
    {
        public bool Shift;
        protected override KeyStates GetKeyStatesFromSystem(Key key) =>
            key == Key.LeftShift && Shift ? KeyStates.Down : KeyStates.None;
    }

    static void CheckUpdate(string root, string dll)
    {
        string target = Directory.CreateDirectory(Path.Combine(root, "installed")).FullName;
        string stage = Directory.CreateDirectory(Path.Combine(root, "staging")).FullName;
        string tip = Path.Combine(target, "HamTypeTip.dll");
        string host = Path.Combine(target, "HamTypeHost.dll");
        string exe = Path.Combine(target, "HamType.exe");
        string extra = Path.Combine(target, "notes.txt");
        File.WriteAllText(extra, "keep");
        File.Copy(dll, tip);
        File.WriteAllText(exe, "previous");
        File.WriteAllText(Path.Combine(stage, "HamTypeHost.dll"), "updated");
        File.WriteAllText(Path.Combine(stage, "HamType.exe"), "updated");
        static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        foreach (string dir in new[] { target, stage })
            File.WriteAllLines(Path.Combine(dir, "HamType.files"), new[] { dir == target ? "HamTypeTip.dll" : "HamTypeHost.dll", "HamType.exe" }
                .Select(name => $"{Hash(Path.Combine(dir, name))}  {name}"));
        string original = Hash(Path.Combine(target, "HamType.files"));
        string replacement = Hash(Path.Combine(stage, "HamType.files"));

        File.WriteAllText(exe, "custom");
        try { Setup.Update(target, stage, (_, _) => { }); throw new Exception("Modified file replaced"); }
        catch (InvalidDataException) { }
        if (File.ReadAllText(exe) != "custom") throw new Exception("Lost local change");
        File.WriteAllText(exe, "previous");
        List<(string File, bool Install)> calls = [];
        var mapped = NativeLibrary.Load(tip);
        try
        {
            try
            {
                Setup.Update(target, stage, (file, add) =>
                {
                    if (Hash(Path.Combine(target, "HamType.files")) != replacement ||
                        File.ReadAllText(host) != "updated" || File.ReadAllText(exe) != "updated")
                        throw new Exception("Registered before the new host was ready");
                    calls.Add((file, add));
                    if (calls.Count == 2) throw new InvalidOperationException("registration failed");
                    if (Hash(tip) != Hash(dll)) throw new Exception("Wrong rollback DLL");
                });
                throw new Exception("Registration failure was lost");
            }
            catch (InvalidOperationException e) when (e.Message == "registration failed") { }
        }
        finally { NativeLibrary.Free(mapped); }
        if (!calls.SequenceEqual([("HamTypeHost.dll", true), ("HamTypeTip.dll", false),
                ("HamTypeTip.dll", true), ("HamTypeHost.dll", false)]) ||
            File.ReadAllText(exe) != "previous" || File.Exists(host) ||
            Hash(Path.Combine(target, "HamType.files")) != original) throw new Exception("Update rollback failed");
        calls.Clear();
        Setup.Update(target, stage, (file, add) => calls.Add((file, add)));
        if (!calls.SequenceEqual([("HamTypeHost.dll", true), ("HamTypeTip.dll", false)]) ||
            File.Exists(tip) || File.ReadAllText(host) != "updated" || File.ReadAllText(exe) != "updated" ||
            File.ReadAllText(extra) != "keep" || Directory.GetFiles(target).Length != 4)
            throw new Exception("Update did not preserve unrelated files");
        Console.WriteLine("PASS: upgrade, mapped TIP rollback, modified and unrelated file preservation");

        File.WriteAllText(exe, "edited");
        var userFolder = Directory.CreateDirectory(Path.Combine(target, "my folder"));
        int removals = 0;
        Setup.Remove(target, () => ++removals, _ => throw new Exception("Unexpected deferred delete"));
        if (removals != 1 || File.Exists(host) || File.ReadAllText(exe) != "edited" ||
            File.ReadAllText(extra) != "keep" || !userFolder.Exists)
            throw new Exception("Uninstall did not preserve other files");

        var clean = Directory.CreateDirectory(Path.Combine(root, "clean")).FullName;
        string active = Path.Combine(clean, "HamTypeTip.dll");
        File.Copy(dll, active);
        Directory.CreateDirectory(Path.Combine(clean, "docs", "readme"));
        string doc = Path.Combine(clean, "docs", "readme", "hamtype.svg");
        File.WriteAllText(doc, "logo");
        File.WriteAllLines(Path.Combine(clean, "HamType.files"),
            [$"{Hash(active)}  HamTypeTip.dll", $@"{Hash(doc)}  docs\readme\hamtype.svg"]);
        mapped = NativeLibrary.Load(active);
        List<string> pending = [];
        try
        {
            Setup.Remove(clean, () => ++removals, pending.Add);
            if (removals != 2 || Directory.Exists(clean)) throw new Exception("Uninstall blocked reinstall");
            Directory.CreateDirectory(clean);
            File.Copy(dll, active);
        }
        finally { NativeLibrary.Free(mapped); }
        foreach (string old in pending)
        {
            if (Directory.Exists(old)) Directory.Delete(old);
            else File.Delete(old);
        }
        if (Hash(active) != Hash(dll)) throw new Exception("Deferred removal affected new install");
        Console.WriteLine("PASS: uninstall, reinstall with mapped TIP, local file and folder preservation");
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var application = new Application();
        var temp = Directory.CreateTempSubdirectory("HamType-window-");
        try
        {
            CheckUpdate(temp.FullName, Path.GetFullPath(Path.Combine(args[0], "..", "HamTypeHost.dll")));
            if (args.Length > 1) LiveUpdate.Check(Path.GetFullPath(Path.Combine(args[0], "..")), args[1]);
            var wordFile = Path.Combine(temp.FullName,"local.json");
            WordBook.Save(wordFile, WordBook.Examples);
            var words = new WordBook(wordFile);
            using var converter = new Converter(words, Path.GetFullPath(args[0]));
            var window = new MainWindow(converter) { ShowActivated = false, ShowInTaskbar = false };
            var editor = (TextBox)window.FindName("Pad");
            var shortcuts = (StackPanel)window.FindName("Choices");
            var choices = (StackPanel)window.FindName("Alternatives");
            var popup = (Popup)window.FindName("CandidatePopup");
            int success = 1;
            window.ContentRendered += async (_, _) =>
            {
                var keyboard = new TestKeyboard();
                void Type(string keys, bool direct = false)
                {
                    foreach (var key in keys)
                    {
                        var text = new TextComposition(InputManager.Current, editor, key.ToString());
                        var input = new TextCompositionEventArgs(Keyboard.PrimaryDevice, text)
                            { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
                        editor.RaiseEvent(input);
                        if (input.Handled == direct) throw new Exception($"Wrong input mode for {key}");
                        if (direct)
                        {
                            input.RoutedEvent = TextCompositionManager.TextInputEvent;
                            editor.RaiseEvent(input);
                        }
                    }
                }
                void KeyDown(Key key, bool handled = true, bool shift = false)
                {
                    keyboard.Shift = shift;
                    var input = new KeyEventArgs(keyboard, PresentationSource.FromVisual(editor), 0, key)
                        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    editor.RaiseEvent(input);
                    if (input.Handled != handled) throw new Exception($"Unexpected handling of {key}");
                }
                void Switch(int vk, bool alt = false)
                {
                    // Mode switches are native messages, outside the routed keyboard.
                    if (!SetKeyboardState(new byte[256])) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    var msg = new MSG { hwnd = new WindowInteropHelper(window).Handle,
                        message = alt ? 0x104 : 0x100, wParam = vk, lParam = alt ? 0x20290001 : 1 };
                    if (!ComponentDispatcher.RaiseThreadMessage(ref msg)) throw new Exception($"Unhandled switch {vk:X}");
                }
                async Task Expect(string expected)
                {
                    long deadline = Environment.TickCount64 + 4000;
                    while (editor.Text != expected && Environment.TickCount64 < deadline)
                        await Task.Delay(15);
                    if (editor.Text != expected) throw new Exception($"Expected {expected}, saw {editor.Text}");
                    Console.WriteLine(editor.Text);
                }
                try
                {
                    if (!await converter.Ready) throw new Exception("Converter not ready");
                    Type("tsu");
                    await Expect("つ");
                    KeyDown(Key.Back);
                    await Expect("");
                    Type("hashi");
                    await Expect("橋");
                    Switch(0xf3); // half/full-width
                    if (shortcuts.Children.Count != 0 || popup.IsOpen) throw new Exception("Stale candidates on mode switch");
                    Type("Hello World! 2.0", direct: true);
                    await Expect("橋Hello World! 2.0");
                    Switch(0xc0, alt: true);
                    Type("tsu");
                    Switch(0x1a); // IME off
                    Type("x", direct: true);
                    Switch(0x16); // IME on
                    Type("tsu");
                    KeyDown(Key.Escape);
                    await Expect("橋Hello World! 2.0つx");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF Backspace, commit on switch, direct English and resume");
                    Type("A");
                    await Expect("A");
                    Type("I");
                    await Expect("AI");
                    KeyDown(Key.Back);
                    await Expect("A");
                    Type("Iwo");
                    await Expect("AIを");
                    Type("tsukau");
                    KeyDown(Key.Return);
                    await Expect("AIを使う");
                    editor.Clear();
                    Type("aishiteru");
                    await Expect("愛してる");
                    KeyDown(Key.Escape);
                    await Expect("");
                    Console.WriteLine("PASS: WPF uppercase AI, Backspace, Japanese continuation and lowercase ai");
                    KeyDown(Key.Left, handled: false);
                    KeyDown(Key.Up, handled: false);
                    KeyDown(Key.Down, handled: false);
                    Type("123");
                    KeyDown(Key.Right, handled: false);
                    Type("4");
                    KeyDown(Key.Up, handled: false);
                    Type("5");
                    KeyDown(Key.Left, handled: false, shift: true);
                    Type("github.com");
                    KeyDown(Key.Down, handled: false);
                    await Expect("12345github.com");
                    editor.Clear();
                    Type("youchuuigo");
                    await Expect("要注意語");
                    KeyDown(Key.Up, handled: false);
                    await Expect("要注意語");
                    editor.Clear();
                    foreach (var (arrow, expected) in new[] { (Key.Up, "アオイ"), (Key.Down, "葵") })
                    {
                        Type("aoi");
                        KeyDown(arrow);
                        await Target(expected, 0, "青い");
                        KeyDown(Key.Escape);
                        Type("aoisantorenrakushiyou");
                        KeyDown(arrow);
                        await Target("青井", 0, "葵");
                        await Expect("青井さんと連絡しよう");
                        KeyDown(Key.Escape);
                        await Expect("");
                    }
                    Type("aoi");
                    await Expect("青い");
                    if (popup.IsOpen) throw new Exception("Unrequested popup");
                    KeyDown(Key.Space);
                    await Expect("葵");
                    void Selected(string value)
                    {
                        if (!popup.IsOpen || !popup.Child.IsVisible || shortcuts.Children.Count != 0 ||
                            AutomationProperties.GetName(choices.Children.OfType<Button>().Single(b => b.Style == window.FindResource("Strong"))) != value ||
                            editor.SelectedText != value)
                            throw new Exception($"Expected {value} selected in the candidate list and document");
                    }
                    static void KanaFirst(StackPanel list, string hiragana, string katakana)
                    {
                        var rows = list.Children.OfType<Button>().Select(AutomationProperties.GetName).ToArray();
                        if (rows.Length < 2 || rows[0] != hiragana || rows[1] != katakana ||
                            rows.Length != rows.Distinct().Count())
                            throw new Exception("Wrong candidate rows: " + string.Join(" / ", rows));
                    }
                    Selected("葵");
                    KanaFirst(choices, "あおい", "アオイ");
                    KeyDown(Key.Right);
                    Selected("葵");
                    KeyDown(Key.Up);
                    Selected("青い");
                    KeyDown(Key.Left);
                    Selected("青い");
                    KeyDown(Key.Up);
                    Selected("アオイ");
                    KeyDown(Key.Down);
                    Selected("青い");
                    KeyDown(Key.Down);
                    Selected("葵");
                    Switch(0x1a);
                    if (popup.IsOpen) throw new Exception("Mode switch left candidate popup open");
                    Type("hello", direct: true);
                    Switch(0x16);
                    Type("desu");
                    KeyDown(Key.Return);
                    await Expect("葵helloです");
                    KeyDown(Key.Up, handled: false);
                    KeyDown(Key.Down, handled: false);
                    if (editor.CaretIndex != editor.Text.Length) throw new Exception("Caret not at end of mixed input");
                    editor.Clear();
                    async Task Target(string expected, int start, string candidate)
                    {
                        // A preview can already equal the final text while the
                        // arrow is still queued behind scoring or a list lookup.
                        // Let the normal dispatcher publish the same request.
                        long deadline = Environment.TickCount64 + 4000;
                        if (!popup.IsOpen || choices.Children.Count == 0)
                            Console.WriteLine($"Waiting for {expected}: selection={editor.SelectedText}, rows={choices.Children.Count}");
                        while ((!popup.IsOpen || choices.Children.Count == 0) && Environment.TickCount64 < deadline)
                            await Task.Delay(15);
                        Selected(expected);
                        if (editor.SelectionStart != start || editor.SelectedText != expected ||
                            !choices.Children.OfType<Button>().Any(b => AutomationProperties.GetName(b) == candidate))
                            throw new Exception($"Selected {editor.SelectedText} at {editor.SelectionStart}; expected {expected} at {start} with candidate {candidate}");
                    }
                    editor.Text = "前後";
                    editor.Select(1, 0);
                    Type("aoisantorenrakushiyou");
                    await Expect("前青井さんと連絡しよう後");
                    KeyDown(Key.Left);
                    await Target("しよう", 8, "仕様");
                    KanaFirst(choices, "しよう", "シヨウ");
                    KeyDown(Key.Escape);
                    await Expect("前後");
                    Type("aoisantorenrakushiyou");
                    await Expect("前青井さんと連絡しよう後");
                    KeyDown(Key.Right);
                    await Target("青井", 1, "葵");
                    KanaFirst(choices, "あおい", "アオイ");
                    var firstBounds = popup.PlacementRectangle;
                    KeyDown(Key.Left);
                    await Target("しよう", 8, "仕様");
                    if (popup.PlacementRectangle.X <= firstBounds.X) throw new Exception("Candidate popup did not follow target");
                    KeyDown(Key.Down);
                    await Target("シヨウ", 8, "しよう");
                    KeyDown(Key.Down);
                    await Target("仕様", 8, "使用");
                    KeyDown(Key.Up);
                    KeyDown(Key.Up);
                    await Target("しよう", 8, "仕様");
                    KeyDown(Key.Left);
                    await Target("連絡", 6, "れんらく");
                    KeyDown(Key.Right);
                    KeyDown(Key.Right);
                    await Target("青井", 1, "葵");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "葵")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Target("葵", 1, "葵");
                    KeyDown(Key.Right);
                    await Target("連絡", 5, "れんらく");
                    KeyDown(Key.Left);
                    KeyDown(Key.Return);
                    await Expect("前葵さんと連絡しよう後");
                    if (popup.IsOpen || editor.CaretIndex != editor.Text.Length - 1 || editor.SelectionLength != 0)
                        throw new Exception("Commit left the target selected");
                    await converter.ConvertAsync("あおい");
                    if (WordBook.Read(wordFile).Single(w => w.Reading == "あおい").Forms is not ["青い", "葵", "青井"])
                        throw new Exception("Mode switch and clicked name should share one group");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF direct arrows, moving highlight, name correction and commit before a suffix");
                    Type("gamennya");
                    await Expect("画面や");
                    Type("settei");
                    KeyDown(Key.Return);
                    await Expect("画面や設定");
                    editor.Clear();
                    Type("ashitakyouyorimosukininareru");
                    KeyDown(Key.Return);
                    await Expect("明日今日よりも好きになれる");
                    editor.Clear();
                    Type("hannei");
                    await Expect("反映");
                    if (popup.IsOpen || editor.SelectionLength != 0) throw new Exception("Unrequested HANNEI selection");
                    KeyDown(Key.Space);
                    await Target("繁栄", 0, "反映");
                    KeyDown(Key.Escape);
                    Type("hannei");
                    KeyDown(Key.Right);
                    await Target("反映", 0, "繁栄");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "はんねい")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Target("はんねい", 0, "反映");
                    KeyDown(Key.Escape);
                    Type("hanneisuruto");
                    await Expect("反映すると");
                    KeyDown(Key.Right);
                    await Target("反映", 0, "繁栄");
                    KeyDown(Key.Escape);
                    await Expect("");
                    Console.WriteLine("PASS: WPF HANNEI defaults to 反映, one Space selects 繁栄, original reading available");
                    foreach (Key arrow in new[] { Key.Left, Key.Right })
                    {
                        Type("hannei");
                        await Expect("反映");
                        KeyDown(arrow, shift: true);
                        await Target("反映", 0, "繁栄");
                        KeyDown(Key.Space);
                        await Target("繁栄", 0, "反映");
                        KeyDown(Key.Escape);
                        await Expect("");
                    }
                    Type("toukyoudaigaku");
                    KeyDown(Key.Right);
                    await Target("東京", 0, "とうきょう");
                    KeyDown(Key.Right, shift: true);
                    await Target("東京大学", 0, "東京大學");
                    KanaFirst(choices, "とうきょうだいがく", "トウキョウダイガク");
                    KeyDown(Key.Left, shift: true);
                    await Target("東京", 0, "とうきょう");
                    KeyDown(Key.Escape);
                    Type("toukyoudaigaku");
                    KeyDown(Key.Left, shift: true);
                    await Target("東京大学", 0, "東京大學");
                    KeyDown(Key.Right, shift: true);
                    await Target("大学", 2, "だいがく");
                    KeyDown(Key.Left, shift: true);
                    await Target("東京大学", 0, "東京大學");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "東京大學")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Target("東京大學", 0, "東京大学");
                    KeyDown(Key.Return);
                    await Expect("東京大學");
                    if (popup.IsOpen || editor.SelectionLength != 0 || editor.CaretIndex != editor.Text.Length)
                        throw new Exception("Joined conversion did not commit");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF Shift+arrows join and shrink 東京大学, click and commit 東京大學");
                    Type("3karahajimaru");
                    KeyDown(Key.Right);
                    await Target("3", 0, "さん");
                    KanaFirst(choices, "さん", "サン");
                    KeyDown(Key.Space);
                    await Target("さん", 0, "3");
                    KeyDown(Key.Return);
                    await Expect("さんから始まる");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF select just the leading 3 and commit さんから始まる");
                    foreach (var (raw, head, tail) in new[] { ("kakuni", "核", "に"), ("kaku2", "書く", "2") })
                    {
                        Type(raw);
                        KeyDown(Key.Right);
                        await Target(head, 0, "角");
                        choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "角")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await Target("角", 0, "かく");
                        KeyDown(Key.Right, shift: true);
                        await Target("角" + tail, 0, "角煮");
                        KanaFirst(choices, "かくに", "カクニ");
                        KeyDown(Key.Left, shift: true);
                        await Target("角", 0, "かく");
                        KeyDown(Key.Right, shift: true);
                        KeyDown(Key.Space);
                        await Target("角煮", 0, "かくに");
                        KeyDown(Key.Return);
                        await Expect("角煮");
                        editor.Clear();
                    }
                    Console.WriteLine("PASS: WPF extend from the open 角 menu to 角に or 角2 and commit 角煮");
                    Type("tenbunosai");
                    await Expect("天賦の才");
                    KeyDown(Key.Right);
                    await Target("天賦", 0, "天武");
                    KanaFirst(choices, "てんぶ", "テンブ");
                    KeyDown(Key.Right);
                    await Target("才", 3, "際");
                    KanaFirst(choices, "さい", "サイ");
                    KeyDown(Key.Escape);
                    await Expect("");
                    Console.WriteLine("PASS: WPF whole-word arrows and candidates for 天賦の才");
                    editor.Text = "前後";
                    editor.Select(1, 0);
                    Type("shitemita");
                    KeyDown(Key.Left);
                    await Target("みた", 3, "見た");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "見た")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Type("!");
                    await Expect("前して見た！後");
                    KeyDown(Key.Left);
                    await Target("見た", 3, "みた");
                    KanaFirst(choices, "みた", "ミタ");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "みた")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Target("みた", 3, "見た");
                    KeyDown(Key.Return);
                    await Expect("前してみた！後");
                    if (popup.IsOpen || editor.SelectionLength != 0 || editor.CaretIndex != editor.Text.Length - 1)
                        throw new Exception("Commit did not restore the caret just after the punctuation");
                    await converter.ConvertAsync("みた");
                    if (WordBook.Read(wordFile).Any(w => w.Reading == "みた"))
                        throw new Exception("Learned a spelling reverted after typing punctuation");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF して見た！ → してみた！ before a suffix without learning a reverted choice");
                    Type("toukyou[]");
                    KeyDown(Key.Space);
                    await Target("『』", 2, "【】");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "【】")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Target("【】", 2, "「」");
                    KeyDown(Key.Return);
                    await Expect("東京【】");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF convert and click a bracket pair after a word");
                    Type("ko-dekkususugoi!");
                    KeyDown(Key.Space);
                    await Expect("codexすごい❗");
                    Selected("❗");
                    KeyDown(Key.Space, shift: true);
                    Selected("！");
                    KeyDown(Key.Space, shift: true);
                    Selected("!");
                    KeyDown(Key.Space);
                    Selected("！");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "‼️")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Selected("‼️");
                    KeyDown(Key.Return);
                    await Expect("codexすごい‼️");
                    if (popup.IsOpen || editor.SelectionLength != 0 || editor.CaretIndex != editor.Text.Length)
                        throw new Exception("Emoji selection left the popup open or caret inside a sequence");
                    editor.Clear();
                    Type("shashinwomita!");
                    await Expect("写真を見た！");
                    shortcuts.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "❗")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Target("❗", 5, "！");
                    KeyDown(Key.Left);
                    await Target("見た", 3, "みた");
                    KeyDown(Key.Up);
                    KeyDown(Key.Up);
                    await Expect("写真をみた❗");
                    KeyDown(Key.Back);
                    await Expect("写真をみた");
                    KeyDown(Key.Escape);
                    await Expect("");
                    Console.WriteLine("PASS: WPF exclamation conversion, click and emoji commit");
                    Type("shindomoderu");
                    await Expect("深度モデル");
                    if (popup.IsOpen) throw new Exception("Automatic choice opened the candidate popup");
                    KeyDown(Key.Space);
                    await Target("深度", 0, "震度");
                    KanaFirst(choices, "しんど", "シンド");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "震度")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    KeyDown(Key.Return);
                    await Expect("震度モデル");
                    await converter.ConvertAsync("しんど");
                    if (WordBook.Read(wordFile).Single(w => w.Reading == "しんど").Forms is not ["深度", "震度"])
                        throw new Exception("WPF did not remember the displayed AI choice and clicked correction");
                    editor.Clear();
                    Console.WriteLine("PASS: WPF live unregistered conversion and manual correction");
                    Type("hashi");
                    await Expect("橋");
                    if (popup.IsOpen) throw new Exception("Unrequested popup");
                    KanaFirst(shortcuts, "はし", "ハシ");
                    ((Button)shortcuts.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Expect("ハシ");
                    Selected("ハシ");
                    KanaFirst(choices, "はし", "ハシ");
                    ((Button)choices.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Expect("はし");
                    Selected("はし");
                    choices.Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "端")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Expect("端");
                    Selected("端");
                    KeyDown(Key.Escape);
                    Console.WriteLine("PASS: WPF kana-first shortcuts, popup rows and click targets");
                    Type("hashi");
                    Type("wotsukattesobawotabeta");
                    await Expect("箸を使ってそばを食べた");
                    Type(".youchuuigowotourokusuru.");
                    await Expect("箸を使ってそばを食べた。要注意語を登録する。");
                    Type("github.com");
                    await Expect("箸を使ってそばを食べた。要注意語を登録する。github.com");
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    await UpdateSettings.Check(temp.FullName);
                    var config = Path.Combine(temp.FullName, "settings.json");
                    var dictionary = Path.Combine(temp.FullName, "local.json");
                    var settings = new SettingsWindow(config, dictionary) { ShowActivated = false, ShowInTaskbar = false };
                    settings.Show();
                    var toggle = (CheckBox)settings.FindName("UseContext");
                    if (toggle.IsChecked != true) throw new Exception("Context should default to on");
                    async Task Toggle(bool enabled)
                    {
                        toggle.IsChecked = enabled;
                        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                        if (ConversionSettings.Read(config).UseContext != enabled) throw new Exception("Setting not saved");
                        var sentence = await converter.ConvertAsync("はしをつかってそばをたべた");
                        if (sentence.Ranked != enabled || !sentence.Parts.Any(p => p.Forms.Contains("箸")))
                            throw new Exception("Context switch changed manual candidates or didn't apply live");
                        var name = await converter.ConvertAsync("こーでっくす");
                        if (name.Text != (enabled ? "codex" : "コーデックス") ||
                            !name.Parts.Any(p => p.Forms.Contains("codex") && p.Forms.Contains("コーデックス")))
                            throw new Exception("Name candidates must stay available with context disabled");
                        var current = await converter.ConvertAsync("しんどもでる");
                        if (current.Text != (enabled ? "深度モデル" : "震度モデル"))
                            throw new Exception("Context toggle must only change automatic Windows ranking");
                    }
                    await Toggle(false);
                    settings.Close();
                    settings = new SettingsWindow(config, dictionary) { ShowActivated = false, ShowInTaskbar = false };
                    settings.Show();
                    toggle = (CheckBox)settings.FindName("UseContext");
                    if (toggle.IsChecked != false) throw new Exception("Setting not retained");
                    await Toggle(true);
                    settings.Close();
                    var wordsWindow = new WordsWindow(dictionary) { ShowActivated = false, ShowInTaskbar = false };
                    wordsWindow.Show();
                    var grid = (DataGrid)wordsWindow.FindName("Rows");
                    ((WordsWindow.Row)grid.Items[0]).Forms = "テスト用の表記";
                    ((Button)wordsWindow.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (wordsWindow.IsVisible || (await converter.ConvertAsync("ようちゅういご")).Text != "テスト用の表記")
                        throw new Exception("Dictionary editor did not save");
                    await Expect("箸を使ってそばを食べた。要注意語を登録する。github.com");
                    Console.WriteLine("PASS: settings, live reload, dictionary and editor preservation");
                    Console.WriteLine("PASS: WPF editor, candidates, automatic selection and punctuation");
                    success = 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { application.Shutdown(); }
            };
            application.Run(window);
            return success;
        }
        finally { temp.Delete(true); }
    }
}
