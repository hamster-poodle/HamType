using System.Windows;

namespace HamType;

public partial class SettingsWindow : Window
{
    readonly string path, words;

    public SettingsWindow(string? path = null, string? words = null)
    {
        InitializeComponent();
        Icon = Desktop.Face;
        this.path = path ?? ConversionSettings.Local;
        this.words = words ?? WordBook.Local;
        Activated += (_, _) => Reload();
        Reload();
    }

    void Reload()
    {
        Problem.Visibility = Visibility.Collapsed;
        try
        {
            UseContext.IsChecked = ConversionSettings.Read(path).UseContext;
            UseContext.IsEnabled = true;
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        {
            UseContext.IsEnabled = false;
            Error("設定を読み込めませんでした。");
        }
        try { WordCount.Text = $"{WordBook.Read(words).Length} 件"; }
        catch (Exception ex) when (WordBook.IsDataError(ex)) { WordCount.Text = ""; }
    }

    void ChangeContext(object sender, RoutedEventArgs e)
    {
        try
        {
            new ConversionSettings { UseContext = UseContext.IsChecked == true }.Save(path);
            Problem.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (WordBook.IsDataError(ex))
        {
            Reload();
            Error("設定を保存できませんでした。");
        }
    }

    void Error(string message)
    {
        Problem.Text = message;
        Problem.Visibility = Visibility.Visible;
    }

    void EditWords(object sender, RoutedEventArgs e) => Desktop.OpenWords();
}
