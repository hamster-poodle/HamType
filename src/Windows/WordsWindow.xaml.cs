using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace HamType;

public partial class WordsWindow : Window
{
    readonly ObservableCollection<Row> entries = [];
    readonly DateTime openedAt;
    readonly string path;

    public sealed class Row
    {
        public string Kana { get; set; } = "";
        public string Forms { get; set; } = "";
    }

    public WordsWindow(string? path = null)
    {
        InitializeComponent();
        Icon = Desktop.Face;
        Rows.ItemsSource = entries;
        this.path = path ?? WordBook.Local;
        openedAt = File.GetLastWriteTimeUtc(this.path);
        try
        {
            foreach (var entry in WordBook.Read(this.path))
                entries.Add(new() { Kana = entry.Reading, Forms = string.Join("、", entry.Forms) });
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        {
            SaveButton.IsEnabled = false;
            Problem.Text = "要注意語ファイルを読み込めません。";
        }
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
            if (openedAt != File.GetLastWriteTimeUtc(path))
                throw new InvalidDataException("別のウィンドウで更新されました。開き直してください。");
            WordBook.Save(path, entries.Select(row =>
                new Entry(row.Kana, row.Forms.Split(['、',','], StringSplitOptions.TrimEntries))));
            Close();
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        { Problem.Text = ex is InvalidDataException ? ex.Message : "保存できませんでした。"; }
    }

    void CancelWords(object sender, RoutedEventArgs e) => Close();
}
