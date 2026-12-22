using Hamster;
using HamType;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

sealed class UpdateSettings : HttpMessageHandler
{
    TaskCompletionSource<HttpResponseMessage> reply = new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => reply.Task;

    public static async Task Check(string root)
    {
        var feed = new UpdateSettings();
        using var http = new HttpClient(feed);
        var updates = new WindowsUpdates("HamType", "0.1.0-preview.9", root, Path.Combine(root, "updates"), http);
        SettingsWindow Create() => new(Path.Combine(root, "settings.json"), Path.Combine(root, "local.json"), updates);
        var settings = Create();
        var toggle = settings.AutomaticUpdates;
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        if (updates.Automatic) throw new Exception("Automatic checks still enabled");

        async Task CheckNow(string? version, string status, Visibility link)
        {
            feed.reply = new();
            var button = settings.CheckUpdates;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (button.IsEnabled || settings.UpdateStatus.Text != "確認中…") throw new Exception("Check not pending");
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Enabled(object sender, DependencyPropertyChangedEventArgs e) => done.TrySetResult();
            button.IsEnabledChanged += Enabled;
            feed.reply.SetResult(version == null ? new(HttpStatusCode.ServiceUnavailable) : new()
            {
                Content = new StringContent($$"""{"HamType":"{{version}}","KoeType":"1.0.0","Bundle":"HamType"}""")
            });
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
            button.IsEnabledChanged -= Enabled;
            if (settings.UpdateStatus.Text != status || settings.UpdateLink.Visibility != link)
                throw new Exception($"Unexpected update result: {settings.UpdateStatus.Text}");
        }

        await CheckNow("0.1.0-preview.9", "最新のバージョンです。", Visibility.Collapsed);
        await CheckNow("0.1.0-preview.10", "新しいバージョンがあります。", Visibility.Visible);
        await CheckNow(null, "更新を確認できませんでした。", Visibility.Visible);
        settings.Close();
        settings = Create();
        if (settings.AutomaticUpdates.IsChecked != false || settings.UpdateLink.Visibility != Visibility.Visible ||
            settings.UpdateLabel.Text != "HamType 0.1.0 Preview 10 の配布ページを開く")
            throw new Exception("Missing cached update or preference");
        settings.Close();
        Console.WriteLine("PASS: manual update checks, disabled automation, failed request and cached release");
    }
}
