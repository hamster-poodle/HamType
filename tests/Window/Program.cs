using HamType;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

static class TestWindow
{
    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var application = new Application();
        var temp = Directory.CreateTempSubdirectory("HamType-window-");
        try
        {
            var words = new WordBook(Path.Combine(temp.FullName,"local.json"));
            using var converter = new Converter(words, Path.GetFullPath(args[0]));
            var window = new MainWindow(converter) { ShowActivated = false, ShowInTaskbar = false };
            var editor = (TextBox)window.FindName("Pad");
            var choices = (StackPanel)window.FindName("Choices");
            int success = 1;
            window.ContentRendered += async (_, _) =>
            {
                void Type(string keys)
                {
                    foreach (var key in keys)
                    {
                        var text = new TextComposition(InputManager.Current, editor, key.ToString());
                        var input = new TextCompositionEventArgs(Keyboard.PrimaryDevice, text)
                            { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
                        editor.RaiseEvent(input);
                        if (!input.Handled) throw new Exception("Unhandled key");
                    }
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
                    Type("hashi");
                    await Expect("橋");
                    if (choices.Children.Count != 3) throw new Exception("Missing choices");
                    Type("wotsukattesobawotabeta");
                    await Expect("箸を使ってそばを食べた");
                    Type(".youchuuigowotourokusuru.");
                    await Expect("箸を使ってそばを食べた。要注意語を登録する。");
                    Type("github.com");
                    await Expect("箸を使ってそばを食べた。要注意語を登録する。github.com");
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Console.WriteLine("PASS: WPF editor, candidates, automatic selection and punctuation");
                    success = 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { window.Close(); }
            };
            application.Run(window);
            return success;
        }
        finally { temp.Delete(true); }
    }
}
