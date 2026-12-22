using System.IO;
using System.Runtime.InteropServices;
using Hamster;
using Forms = System.Windows.Forms;

namespace HamType;

static class UpdateNotice
{
    public static Task WatchAsync(CancellationToken stop, Action? changed = null) =>
        Task.Run(() => WindowsUpdates.Current.WatchAsync(update =>
        {
            if (stop.IsCancellationRequested) return Task.FromResult(false);
            var sent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                changed?.Invoke();
                // The IME broker has no message loop. Start one only for an actual notification.
                var thread = new Thread(() => Show(update, stop, sent)) { Name = "HamType update" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            catch (Exception ex) when (ex is ThreadStartException or ThreadStateException or InvalidOperationException or ExternalException)
            {
                return Task.FromResult(false);
            }
            return sent.Task;
        }, stop), stop);

    static void Show(UpdateInfo update, CancellationToken stop, TaskCompletionSource<bool> sent)
    {
        try
        {
            using var ui = new Forms.WindowsFormsSynchronizationContext();
            using var cancel = stop.Register(() => ui.Post(_ => Forms.Application.ExitThread(), null));
            using var timeout = new Forms.Timer { Interval = 60000 };
            using var image = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "HamType.ico"));
            using var icon = new Forms.NotifyIcon { Icon = image, Text = "HamType の配布ページを開く" };
            void Open()
            {
                if (update.Open()) Forms.Application.ExitThread();
                else icon.ShowBalloonTip(10000, "HamType", "配布ページを開けませんでした。", Forms.ToolTipIcon.Warning);
            }
            icon.BalloonTipClicked += (_, _) => Open();
            icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
            timeout.Tick += (_, _) => Forms.Application.ExitThread();
            if (stop.IsCancellationRequested) return;
            icon.Visible = true;
            if (stop.IsCancellationRequested) return;
            icon.ShowBalloonTip(10000, "HamType の更新", $"{update.Label(true)} が公開されました。\nクリックして配布ページを開く",
                Forms.ToolTipIcon.Info);
            sent.SetResult(true);
            timeout.Start();
            Forms.Application.Run();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or ExternalException)
        {
            // The cached release is still available in Settings if the shell cannot show it.
        }
        finally { sent.TrySetResult(false); }
    }
}
