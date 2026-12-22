using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;

namespace HamType;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && Setup.Handles(args[0])) return Setup.Run(args[0]);
        // Keep the typing window and IME broker responsive during background work.
        try
        {
            using var process = Process.GetCurrentProcess();
            if (process.PriorityClass == ProcessPriorityClass.Normal)
                process.PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Managed PCs may restrict priority changes. Keep input available.
        }
        // Already-open applications may still have the old TIP mapped after an update.
        if (args is ["--engine"]) return Broker.Serve(null);
        if (args is ["--engine", var instanceId, "v2" or "v3"] && ulong.TryParse(instanceId, out var brokerId))
            return Broker.Serve(brokerId, args[2] == "v3" ? 3 : 2);
        if (args is ["--engine", ..])
            return args is [_, var instance] && ulong.TryParse(instance, out var id) ? Broker.Serve(id) : 1;
        return Desktop.Run(args);
    }
}

// The TSF adapter is a small native DLL. Only this per-user process loads the language model.
// One open pipe = one composition. Only confirmed word corrections are saved.
static class Broker
{
    static int clients;
    public static int Serve(ulong? id, int version = 1)
    {
        string name = $"HamType.v{version}.{Process.GetCurrentProcess().SessionId}";
        if (id.HasValue) name += $".{id}";
        using var owner = new Mutex(true, @"Local\" + name, out bool first);
        if (!first) return 0;
        var dictionary = AppContext.GetData("HamType.DictionaryPath") as string;
        using var engine = new Converter(new WordBook(dictionary));
        using var stop = new CancellationTokenSource();
        try
        {
            // Publish the pipe first. The isolated TSF test profile must stay offline.
            var listening = Listen(engine, name, version);
            if (dictionary == null && !listening.IsCompleted) _ = UpdateNotice.WatchAsync(stop.Token);
            listening.GetAwaiter().GetResult();
        }
        catch (IOException) { return 2; }
        finally { stop.Cancel(); }
        return 0;
    }

    static async Task Listen(Converter engine, string name, int version)
    {
        // Warm up the command path before making the pipe visible to the first caller.
        using (var first = new Composer(engine)) first.Step('a');
        while (true)
        {
            var server = new NamedPipeServerStream(name, PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Message,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 128, 32768);
            using var idle = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try { await server.WaitForConnectionAsync(idle.Token); }
            catch (OperationCanceledException)
            {
                server.Dispose();
                if (Volatile.Read(ref clients) == 0) return;
                continue;
            }
            Interlocked.Increment(ref clients);
            _ = ProcessClient(server, engine, version);
        }
    }

    static async Task ProcessClient(NamedPipeServerStream pipe, Converter engine, int version)
    {
        using (pipe)
        using (var composer = new Composer(engine, deferLearning: true))
        try
        {
            byte[] request = new byte[512];
            while (true)
            {
                int read = await pipe.ReadAsync(request);
                if (read < 2 || read % 2 != 0 || !pipe.IsMessageComplete) break;
                // The TIP acknowledges a successful TSF edit. A lost connection
                // or rejected edit discards the unconfirmed choices on disposal.
                if (version == 3 && read == 2 && BitConverter.ToChar(request, 0) is '\x0e' or '\x0f')
                {
                    composer.Confirm(includeLive: request[0] == 0x0f);
                    await pipe.WriteAsync(new byte[12]);
                    continue;
                }
                Update result = default;
                string committed = "";
                for (int i = 0; i < read; i += 2)
                {
                    result = composer.Step(BitConverter.ToChar(request, i));
                    committed += result.Commit;
                }
                string text = committed + result.Live;
                if (text.Length > 16000) break;
                int header = version switch { 3 => 12, 2 => 8, _ => 4 };
                bool choosing = version == 3 && result.Choosing;
                var options = choosing && result.Options.Length > 1 ? result.Options : [];
                int bytes = header + text.Length * 2;
                int listBytes = 0;
                foreach (string item in options) listBytes += 2 + item.Length * 2;
                // The composition always takes priority over the optional list.
                if (bytes + listBytes > 32768) { options = []; listBytes = 0; }
                byte[] reply = new byte[bytes + listBytes];
                reply[0] = (byte)((result.Pending ? 1 : 0) | (choosing ? 2 : 0));
                BitConverter.TryWriteBytes(reply.AsSpan(2), (ushort)committed.Length);
                if (version >= 2)
                {
                    BitConverter.TryWriteBytes(reply.AsSpan(4), (ushort)result.TargetStart);
                    BitConverter.TryWriteBytes(reply.AsSpan(6), (ushort)result.TargetLength);
                }
                if (version == 3)
                {
                    if (composer.HasCorrections) reply[0] |= 4;
                    if (composer.HasLiveCorrections) reply[0] |= 8;
                    if (composer.Submitted) reply[0] |= 16;
                    if (composer.PassVerticalArrows) reply[0] |= 32;
                    BitConverter.TryWriteBytes(reply.AsSpan(8), (ushort)result.Live.Length);
                    BitConverter.TryWriteBytes(reply.AsSpan(10), (ushort)(options.Length > 0 ? result.Selected : 0));
                }
                Encoding.Unicode.GetBytes(text, reply.AsSpan(header));
                foreach (string item in options)
                {
                    BitConverter.TryWriteBytes(reply.AsSpan(bytes), (ushort)item.Length);
                    bytes += 2;
                    bytes += Encoding.Unicode.GetBytes(item, reply.AsSpan(bytes));
                }
                await pipe.WriteAsync(reply);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ArgumentException) { }
        finally { Interlocked.Decrement(ref clients); }
    }
}
