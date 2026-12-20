using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Hamster.Spelling;

namespace HamType;

public partial class MainWindow : Window
{
    readonly Composer composer;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    int anchor, length;
    string live = "";
    bool applying, choosing, japaneseMode = true;
    string[] displayed = [];
    int selected = -1;

    public MainWindow(Converter engine)
    {
        composer = new(engine, deferLearning: true);
        InitializeComponent();
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        if (version != null) Title += " · " + version.InformationalVersion.Split('+')[0];
        Icon = Desktop.Face;
        timer.Tick += (_, _) => Apply(Composer.Poll);
        Pad.TextChanged += (_, _) =>
        {
            Hint.Visibility = Pad.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Copy.IsEnabled = Pad.Text.Length != 0;
            Copy.Content = "コピー";
        };
        Copy.IsEnabled = false;
        ShowHints();
        Deactivated += (_, _) => Finish();
        LocationChanged += (_, _) =>
        {
            if (!CandidatePopup.IsOpen) return;
            CandidatePopup.IsOpen = false;
            PositionChoices();
        };
        Pad.LayoutUpdated += (_, _) => PositionChoices();
        Loaded += async (_, _) =>
        {
            Pad.Focus();
            bool ready = await engine.Ready;
            Light.Fill = ready ? Brushes.SeaGreen : Brushes.DarkOrange;
            Model.Text = !engine.HasJapanese ? "日本語の言語機能が必要です" :
                engine.HasModel ? "mmBERT-small  ·  ローカル" : "辞書変換のみ";
        };
        // The pad runs without the system IME. VK_IME_ON/OFF have no WPF Key
        // equivalents, so handle the switch before WPF translates the key.
        ComponentDispatcher.ThreadFilterMessage += InputModeKey;
        InputLanguageManager.Current.InputLanguageChanged += LanguageChanged;
        Closed += (_, _) =>
        {
            ComponentDispatcher.ThreadFilterMessage -= InputModeKey;
            InputLanguageManager.Current.InputLanguageChanged -= LanguageChanged;
            timer.Stop();
            composer.Dispose();
        };
    }

    void ShowHints() => ReadingLine.Text = japaneseMode ? "← →   文節　　↑ ↓   候補　　Space   候補一覧　　Enter   確定" : "英数";

    void SetMode(bool japanese)
    {
        if (japaneseMode == japanese) return;
        Finish();
        japaneseMode = japanese;
        Hint.Text = japanese ? "ローマ字で入力" : "英数入力";
        ShowHints();
    }

    void LanguageChanged(object sender, InputLanguageEventArgs e)
    {
        if (!Pad.IsKeyboardFocused) return;
        string language = e.NewLanguage.TwoLetterISOLanguageName;
        if (language is "ja" or "en") SetMode(language == "ja");
    }

    void InputModeKey(ref MSG msg, ref bool handled)
    {
        const int keyDown = 0x100, sysKeyDown = 0x104;
        const int imeOn = 0x16, imeOff = 0x1a;
        if (handled || msg.message is not (keyDown or sysKeyDown) || !Pad.IsKeyboardFocused ||
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Windows)) != 0) return;
        int vk = (int)msg.wParam;
        bool japanese;
        switch (KeyInterop.KeyFromVirtualKey(vk))
        {
            case Key.HanjaMode or Key.DbeSbcsChar or Key.DbeDbcsChar:
            case Key.Oem3 when msg.message == sysKeyDown && ((msg.lParam >> 16) & 0xff) == 0x29:
                japanese = !japaneseMode;
                break;
            case Key.ImeNonConvert or Key.DbeAlphanumeric:
            case Key.None when vk == imeOff:
                japanese = false;
                break;
            case Key.ImeConvert or Key.KanaMode or Key.DbeHiragana:
            case Key.None when vk == imeOn:
                japanese = true;
                break;
            default: return;
        }
        handled = true;
        if ((msg.lParam & (1 << 30)) == 0) SetMode(japanese);
    }

    void Typed(object sender, TextCompositionEventArgs e)
    {
        if (!japaneseMode || e.Text.Length == 0 || !e.Text.All(c => c is >= '!' and <= '~')) return;
        e.Handled = true;
        foreach (char c in e.Text) Apply(c);
    }

    void KeyPressed(object sender, KeyEventArgs e)
    {
        if (!composer.Active) return;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt)) Finish();
            return;
        }
        char cmd = e.Key switch
        {
            Key.Back => '\b', Key.Escape => '\x1b', Key.Return => '\r',
            Key.Tab => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? Composer.PreviousClause : Composer.NextClause,
            Key.Left when Keyboard.Modifiers == ModifierKeys.None => Composer.Left,
            Key.Right when Keyboard.Modifiers == ModifierKeys.None => Composer.Right,
            Key.Up when Keyboard.Modifiers == ModifierKeys.None => Composer.Up,
            Key.Down when Keyboard.Modifiers == ModifierKeys.None => Composer.Down,
            Key.Space => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? Composer.Previous : ' ',
            Key.F6 => Composer.Hiragana, Key.F7 => Composer.Katakana, Key.F10 => Composer.Latin,
            _ => '\0'
        };
        if (cmd != '\0' && (!composer.Submitted || cmd == '\b'))
        {
            Apply(cmd);
            // Leave cursor movement to the editor for literal text with no target.
            if (cmd is Composer.Left or Composer.Right or Composer.Up or Composer.Down && !choosing) Finish();
            else e.Handled = true;
        }
        else if (cmd != '\0' || e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.Up or Key.Down or Key.Delete)
            Finish();
    }

    void Apply(char key)
    {
        if (!composer.Active)
        {
            if (key == Composer.Poll) { timer.Stop(); return; }
            anchor = Pad.SelectionStart;
            length = Pad.SelectionLength;
        }
        Update next = composer.Step(key);
        applying = true;
        try
        {
            string replacement = next.Commit + next.Live;
            if (length != replacement.Length || !Pad.Text.AsSpan(anchor, length).SequenceEqual(replacement))
            {
                Pad.Select(anchor, length);
                Pad.SelectedText = replacement;
            }
            composer.Confirm();
            anchor += next.Commit.Length;
            live = next.Live;
            length = live.Length;
            int start = anchor + (next.TargetLength > 0 ? next.TargetStart : length);
            if (Pad.SelectionStart != start || Pad.SelectionLength != next.TargetLength)
            {
                Pad.Select(start, next.TargetLength);
                int line = Pad.GetLineIndexFromCharacterIndex(start);
                if (line >= 0) Pad.ScrollToLine(line);
            }
            timer.IsEnabled = next.Pending;
            if (next.Kana.Length == 0) ShowHints();
            else ReadingLine.Text = next.Kana;
            if (choosing != next.Choosing || !displayed.SequenceEqual(next.Options) || selected != next.Selected)
                RenderChoices(next);
        }
        finally { applying = false; }
        PositionChoices();
    }

    // WPF renders emoji as monochrome glyphs. Show their intended color
    // in the picker and send the original Unicode string to the editor.
    static TextBlock CandidateText(string text)
    {
        var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        if (text is "❗" or "❕" or "‼️" or "⁉️")
        {
            label.FontFamily = new FontFamily("Segoe UI Symbol");
            if (text != "❕") label.Foreground = Brushes.IndianRed;
        }
        return label;
    }

    void RenderChoices(Update state)
    {
        Choices.Children.Clear();
        Alternatives.Children.Clear();
        choosing = state.Choosing;
        displayed = state.Options;
        selected = state.Selected;
        if (choosing)
        {
            if (displayed.Length < 2) return;
            int first = ConversionNavigation.FirstRow(selected, displayed.Length);
            for (int i = first; i < Math.Min(first + ConversionNavigation.CandidateRows, displayed.Length); ++i)
            {
                int index = i;
                var row = new DockPanel();
                var counter = new TextBlock
                {
                    Text = $"{selected + 1} / {displayed.Length}", VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(14, 0, 0, 0), Foreground = Brushes.White, FontSize = 12,
                    FontFamily = new FontFamily("Segoe UI"), Visibility = i == selected ? Visibility.Visible : Visibility.Hidden
                };
                DockPanel.SetDock(counter, Dock.Right);
                row.Children.Add(counter);
                row.Children.Add(CandidateText(displayed[i]));
                var button = new Button
                {
                    Content = row, Focusable = false, FontSize = 17, Height = 34,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 0, 10, 0),
                    BorderThickness = new Thickness(0), FontWeight = FontWeights.Normal
                };
                if (displayed[i].Length > 16) button.ToolTip = displayed[i];
                System.Windows.Automation.AutomationProperties.SetName(button, displayed[i]);
                if (i == selected) button.Style = (Style)FindResource("Strong");
                button.Click += (_, _) => Apply((char)(Composer.FirstCandidate + index));
                Alternatives.Children.Add(button);
            }
            return;
        }
        int count = Math.Min(4, displayed.Length);
        for (int i = 0; i < count; i++)
        {
            // Keep the first shortcuts in place after choosing a later row.
            int index = i == count - 1 && selected >= count ? selected : i;
            var label = CandidateText(displayed[index]);
            label.MaxWidth = 75;
            var button = new Button
            {
                Content = label,
                Padding = new Thickness(10,5,10,5), Margin = new Thickness(6,0,0,0),
                ToolTip = displayed[index], Focusable = false
            };
            System.Windows.Automation.AutomationProperties.SetName(button, displayed[index]);
            if (index == selected) button.Style = (Style)FindResource("Strong");
            button.Click += (_, _) =>
            {
                if (index == selected) return;
                // Open without cycling past the current spelling first.
                Apply(Composer.Right);
                Apply((char)(Composer.FirstCandidate + index));
            };
            Choices.Children.Add(button);
        }
    }

    void PositionChoices()
    {
        if (applying || (!choosing && !CandidatePopup.IsOpen)) return;
        if (!choosing || Alternatives.Children.Count == 0 || !Pad.IsVisible)
        {
            CandidatePopup.IsOpen = false;
            return;
        }
        var bounds = Pad.GetRectFromCharacterIndex(Pad.SelectionStart);
        if (bounds.IsEmpty || bounds.Bottom < 0 || bounds.Top > Pad.ActualHeight)
        {
            CandidatePopup.IsOpen = false;
            return;
        }
        // GetRectFromCharacterIndex measures the glyph, not the full 38-DIP selected line.
        bounds.Inflate(0, 10);
        CandidatePopup.PlacementRectangle = bounds;
        CandidatePopup.IsOpen = true;
    }

    void Finish() { if (composer.Active) Apply(Composer.Release); }
    void BeforeMouse(object s, MouseButtonEventArgs e) => Finish();
    void LeavePad(object s, KeyboardFocusChangedEventArgs e) => Finish();
    void SelectionMoved(object s, RoutedEventArgs e)
    {
        if (applying || !composer.Active || (!choosing && Pad.SelectionStart == anchor + length && Pad.SelectionLength == 0)) return;
        // An outside edit or caret move accepts the visible text. Never apply a late result there.
        if (composer.HasLiveCorrections && anchor + length <= Pad.Text.Length &&
            Pad.Text.AsSpan(anchor, length).SequenceEqual(live)) composer.Confirm(includeLive: true);
        composer.Reset();
        live = "";
        timer.Stop();
        ShowHints();
        RenderChoices(new("", "", false, "", [], -1));
        PositionChoices();
    }

    void CopyText(object sender, RoutedEventArgs e)
    {
        Finish();
        try { Clipboard.SetText(Pad.Text); Copy.Content = "コピー済み"; }
        catch (System.Runtime.InteropServices.COMException) { Copy.Content = "再試行"; }
    }

    void EditWords(object sender, RoutedEventArgs e) => Desktop.OpenWords();
    void OpenSettings(object sender, RoutedEventArgs e) => Desktop.OpenSettings();
}
