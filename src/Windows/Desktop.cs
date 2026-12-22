using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace HamType;

// Menu commands target the UI process for this copy of HamType. Reopening a
// window restores it, including any text or dictionary edits still in progress.
static class Desktop
{
    enum Page : byte { Editor = 1, Settings, Words }
    public static readonly BitmapFrame Face = new IconBitmapDecoder(
        new Uri(Path.Combine(AppContext.BaseDirectory, "HamType.ico")),
        BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth)!;

    static void Show<T>(Func<T> create) where T : Window
    {
        T? window = Application.Current.Windows.OfType<T>().FirstOrDefault();
        if (window == null) { create().Show(); return; }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public static void OpenWords() => Show(() => new WordsWindow());
    public static void OpenSettings() => Show(() => new SettingsWindow());

    static void Open(Page page)
    {
        switch (page)
        {
            case Page.Settings: OpenSettings(); break;
            case Page.Words: OpenWords(); break;
            case Page.Editor:
                Show(() =>
                {
                    var engine = new Converter();
                    var editor = new MainWindow(engine);
                    editor.Closed += (_, _) => engine.Dispose();
                    return editor;
                });
                break;
        }
    }

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int pid);

    public static int Run(string[] args)
    {
        Page page = args switch { ["--words"] => Page.Words, ["--settings"] => Page.Settings, _ => Page.Editor };
        var id = SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant()));
        string name = $"HamType.UI.{Process.GetCurrentProcess().SessionId}.{Convert.ToHexString(id, 0, 8)}";
        using var owner = new Mutex(true, @"Local\" + name, out bool first);
        if (!first)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(1500);
                if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out int pid)) return 1;
                using var server = Process.GetProcessById(pid);
                if (!string.Equals(server.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                    return 1;
                AllowSetForegroundWindow(pid);
                client.WriteByte((byte)page);
                return 0;
            }
            catch (Exception e) when (e is IOException or TimeoutException or ArgumentException
                or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { return 1; }
        }

        var app = new Application();
        using var listener = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var done = new CancellationTokenSource();
        app.Startup += (_, _) =>
        {
            _ = Listen(listener, done.Token);
            Open(page);
            _ = UpdateNotice.WatchAsync(done.Token, () => app.Dispatcher.InvokeAsync(() =>
                app.Windows.OfType<SettingsWindow>().FirstOrDefault()?.RefreshUpdates()));
        };
        app.Exit += (_, _) => done.Cancel();
        return app.Run();
    }

    static async Task Listen(NamedPipeServerStream listener, CancellationToken done)
    {
        byte[] request = new byte[1];
        while (!done.IsCancellationRequested)
        {
            try
            {
                await listener.WaitForConnectionAsync(done);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(done);
                timeout.CancelAfter(1500);
                if (await listener.ReadAsync(request, timeout.Token) == 1) Open((Page)request[0]);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
            finally { if (listener.IsConnected) listener.Disconnect(); }
        }
    }
}
