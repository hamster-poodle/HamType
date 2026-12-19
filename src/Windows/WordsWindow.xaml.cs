using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace HamType;

public partial class WordsWindow : Window
{
    readonly ObservableCollection<Row> entries = [];
    readonly WordBook book;

    public sealed class Row
    {
        public string Kana { get; set; } = "";
        public string Forms { get; set; } = "";
        public string[] Original { get; init; } = [];
    }

    public WordsWindow(string? path = null)
    {
        InitializeComponent();
        Icon = Desktop.Face;
        Rows.ItemsSource = entries;
        book = new(path);
        try
        {
            foreach (var entry in book.Read())
                entries.Add(new() { Kana = entry.Reading, Forms = string.Join("、", entry.Forms), Original = entry.Forms });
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
            // A voice correction can itself contain commas.
            book.Save(entries.Select(row => new Entry(row.Kana,
                row.Forms == string.Join("、", row.Original) ? row.Original : row.Forms.Split(['、',',']))));
            Close();
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        { Problem.Text = ex is InvalidDataException ? ex.Message : "保存できませんでした。"; }
    }

    void CancelWords(object sender, RoutedEventArgs e) => Close();
}
