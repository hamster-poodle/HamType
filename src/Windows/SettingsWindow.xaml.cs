using System.Windows;
using Hamster;

namespace HamType;

public partial class SettingsWindow : Window
{
    readonly string path, words;
    readonly WindowsUpdates updates;
    UpdateInfo? available;

    public SettingsWindow(string? path = null, string? words = null)
        : this(path, words, WindowsUpdates.Current) { }

    internal SettingsWindow(string? path, string? words, WindowsUpdates updates)
    {
        this.updates = updates;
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
        RefreshUpdates();
    }

    internal void RefreshUpdates()
    {
        AutomaticUpdates.IsChecked = updates.Automatic;
        var next = updates.Available;
        if (available != next) UpdateStatus.Text = "";
        available = next;
        UpdateLink.Visibility = available == null ? Visibility.Collapsed : Visibility.Visible;
        if (available != null) UpdateLabel.Text = $"{available.Label(true)} の配布ページを開く";
    }

    void ChangeAutomatic(object sender, RoutedEventArgs e)
    {
        if (updates.SetAutomatic(AutomaticUpdates.IsChecked == true))
        {
            Problem.Visibility = Visibility.Collapsed;
            return;
        }
        AutomaticUpdates.IsChecked = updates.Automatic;
        Error("更新の設定を保存できませんでした。");
    }

    async void CheckNow(object sender, RoutedEventArgs e)
    {
        CheckUpdates.IsEnabled = false;
        UpdateStatus.Text = "確認中…";
        bool success = await updates.CheckAsync();
        RefreshUpdates();
        UpdateStatus.Text = !success ? "更新を確認できませんでした。" :
            available == null ? "最新のバージョンです。" : "新しいバージョンがあります。";
        CheckUpdates.IsEnabled = true;
    }

    void OpenUpdate(object sender, RoutedEventArgs e)
    {
        if (available?.Open() == false) Error("配布ページを開けませんでした。");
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
