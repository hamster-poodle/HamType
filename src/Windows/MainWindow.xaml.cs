using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HamType;

public partial class MainWindow : Window
{
    readonly Composer composer;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    int anchor, length;
    bool applying;
    string[] displayed = [];
    int selected = -1;
    readonly ObservableCollection<Row> entries = [];
    DateTime openedAt;
    public sealed class Row
    {
        public string Kana { get; set; } = "";
        public string Forms { get; set; } = "";
    }

    public MainWindow(Converter engine)
    {
        composer = new(engine);
        InitializeComponent();
        var frames = new IconBitmapDecoder(new Uri(Path.Combine(AppContext.BaseDirectory, "HamType.ico")),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames;
        Icon = frames.OrderByDescending(frame => frame.PixelWidth).First();
        Rows.ItemsSource = entries;
        timer.Tick += (_, _) => Apply(Composer.Poll);
        Pad.TextChanged += (_, _) =>
        {
            Hint.Visibility = Pad.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Copy.IsEnabled = Pad.Text.Length != 0;
            Copy.Content = "コピー";
        };
        Copy.IsEnabled = false;
        ShowHints();
        Loaded += async (_, _) =>
        {
            Pad.Focus();
            bool ready = await engine.Ready;
            Light.Fill = ready ? Brushes.SeaGreen : Brushes.DarkOrange;
            Model.Text = !engine.HasJapanese ? "日本語の言語機能が必要です" :
                engine.HasModel ? "mmBERT-small  ·  ローカル" : "辞書変換のみ";
        };
        Closed += (_, _) => { timer.Stop(); composer.Dispose(); };
    }

    void ShowHints() => ReadingLine.Text = "Space   候補切替　　Tab   次の語　　Enter   確定";

    void Typed(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0 || !e.Text.All(c => c is >= '!' and <= '~')) return;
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
            Key.Back => '\b', Key.Escape => '\x1b', Key.Return => '\r', Key.Tab => '\t',
            Key.Space => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? Composer.Previous : ' ',
            Key.F6 => Composer.Hiragana, Key.F7 => Composer.Katakana, Key.F10 => Composer.Latin,
            _ => '\0'
        };
        if (cmd != '\0') { e.Handled = true; Apply(cmd); }
        else if (e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.Up or Key.Down or Key.Delete)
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
                Pad.Select(anchor + replacement.Length, 0);
                int line = Pad.GetLineIndexFromCharacterIndex(Pad.CaretIndex);
                if (line >= 0) Pad.ScrollToLine(line);
            }
            anchor += next.Commit.Length;
            length = next.Live.Length;
            timer.IsEnabled = next.Pending;
            if (next.Kana.Length == 0) ShowHints();
            else ReadingLine.Text = next.Kana;
            if (!displayed.SequenceEqual(next.Options) || selected != next.Selected) RenderChoices(next);
        }
        finally { applying = false; }
    }

    void RenderChoices(Update state)
    {
        Choices.Children.Clear();
        displayed = state.Options;
        selected = state.Selected;
        int count = Math.Min(4, displayed.Length);
        for (int i = 0; i < count; i++)
        {
            int index = displayed.Length <= count ? i : (selected + i) % displayed.Length;
            var button = new Button
            {
                Content = new TextBlock { Text = displayed[index], MaxWidth = 75, TextTrimming = TextTrimming.CharacterEllipsis },
                Padding = new Thickness(10,5,10,5), Margin = new Thickness(6,0,0,0),
                ToolTip = displayed[index], Focusable = false
            };
            if (index == selected) button.Style = (Style)FindResource("Strong");
            button.Click += (_, _) =>
            {
                int steps = (index - selected + displayed.Length) % displayed.Length;
                for (int j = 0; j < steps; j++) Apply(' ');
            };
            Choices.Children.Add(button);
        }
    }

    void Finish() { if (composer.Active) Apply('\r'); }
    void BeforeMouse(object s, MouseButtonEventArgs e) => Finish();
    void LeavePad(object s, KeyboardFocusChangedEventArgs e) => Finish();
    void SelectionMoved(object s, RoutedEventArgs e)
    {
        if (applying || !composer.Active || (Pad.SelectionStart == anchor + length && Pad.SelectionLength == 0)) return;
        // An outside edit or caret move accepts the visible text. Never apply a late result there.
        composer.Reset();
        timer.Stop();
        ShowHints();
        RenderChoices(new("", "", false, "", [], -1));
    }

    void CopyText(object sender, RoutedEventArgs e)
    {
        Finish();
        try { Clipboard.SetText(Pad.Text); Copy.Content = "コピー済み"; }
        catch (System.Runtime.InteropServices.COMException) { Copy.Content = "再試行"; }
    }

    void EditWords(object sender, RoutedEventArgs e)
    {
        Finish();
        Problem.Text = "";
        entries.Clear();
        SaveButton.IsEnabled = true;
        openedAt = File.GetLastWriteTimeUtc(WordBook.Local);
        try
        {
            foreach (var entry in WordBook.Read(WordBook.Local))
                entries.Add(new() { Kana = entry.Reading, Forms = string.Join("、", entry.Forms) });
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        {
            SaveButton.IsEnabled = false;
            Problem.Text = "要注意語ファイルを読み込めません。";
        }
        try
        {
            var groups = WordBook.FromKoeType(WordBook.Shared);
            SharedInfo.Text = groups.Length == 0 ? "" : $"KoeType から参照中　{groups.Length} 組";
            SharedInfo.ToolTip = string.Join("\n", groups.Select(g => string.Join("・", g)));
        }
        catch (Exception ex) when (WordBook.IsDataError(ex)) { SharedInfo.Text = "KoeType の辞書を読み込めません。"; }
        Writing.Visibility = OpenWords.Visibility = Visibility.Collapsed;
        Dictionary.Visibility = Visibility.Visible;
    }

    void AddRow(object sender, RoutedEventArgs e)
    {
        var row = new Row();
        entries.Add(row);
        Rows.SelectedItem = row;
        Rows.ScrollIntoView(row);
        Rows.CurrentCell = new(row, Rows.Columns[0]);
        Rows.Focus();
        Rows.BeginEdit();
    }

    void DeleteRow(object sender, RoutedEventArgs e)
    {
        if (Rows.SelectedItem is Row row) entries.Remove(row);
    }

    void SaveWords(object sender, RoutedEventArgs e)
    {
        Rows.CommitEdit(DataGridEditingUnit.Cell,true);
        Rows.CommitEdit(DataGridEditingUnit.Row,true);
        try
        {
            if (openedAt != File.GetLastWriteTimeUtc(WordBook.Local))
                throw new InvalidDataException("別のウィンドウで更新されました。開き直してください。");
            WordBook.Save(WordBook.Local, entries.Select(row =>
                new Entry(row.Kana, row.Forms.Split(['、',','], StringSplitOptions.TrimEntries))));
            CancelWords(sender,e);
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        { Problem.Text = ex is InvalidDataException ? ex.Message : "保存できませんでした。"; }
    }

    void CancelWords(object sender, RoutedEventArgs e)
    {
        Dictionary.Visibility = Visibility.Collapsed;
        Writing.Visibility = OpenWords.Visibility = Visibility.Visible;
        Pad.Focus();
    }
}
