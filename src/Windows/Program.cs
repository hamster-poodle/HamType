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
        // Already-open applications may still have the old TIP mapped after an update.
        if (args is ["--engine"]) return Broker.Serve(null);
        if (args is ["--engine", var instanceV2, "v2"] && ulong.TryParse(instanceV2, out var idV2))
            return Broker.Serve(idV2, 2);
        if (args is ["--engine", ..])
            return args is [_, var instance] && ulong.TryParse(instance, out var id) ? Broker.Serve(id) : 1;
        return Desktop.Run(args);
    }
}

// The TSF adapter is a small native DLL. Only this per-user process loads the language model.
// One open pipe = one composition. No text survives disconnect or goes into a log.
static class Broker
{
    static int clients;
    public static int Serve(ulong? id, int version = 1)
    {
        string name = $"HamType.v{version}.{Process.GetCurrentProcess().SessionId}";
        if (id.HasValue) name += $".{id}";
        using var owner = new Mutex(true, @"Local\" + name, out bool first);
        if (!first) return 0;
        using var engine = new Converter();
        try { Listen(engine, name, version).GetAwaiter().GetResult(); }
        catch (IOException) { return 2; }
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
        using (var composer = new Composer(engine))
        try
        {
            byte[] request = new byte[512];
            while (true)
            {
                int read = await pipe.ReadAsync(request);
                if (read < 2 || read % 2 != 0 || !pipe.IsMessageComplete) break;
                Update result = default;
                string committed = "";
                for (int i = 0; i < read; i += 2)
                {
                    result = composer.Step(BitConverter.ToChar(request, i));
                    committed += result.Commit;
                }
                string text = committed + result.Live;
                if (text.Length > 16000) break;
                int header = version == 2 ? 8 : 4;
                byte[] reply = new byte[header + text.Length * 2];
                reply[0] = result.Pending ? (byte)1 : (byte)0;
                BitConverter.TryWriteBytes(reply.AsSpan(2), (ushort)committed.Length);
                if (version == 2)
                {
                    BitConverter.TryWriteBytes(reply.AsSpan(4), (ushort)result.TargetStart);
                    BitConverter.TryWriteBytes(reply.AsSpan(6), (ushort)result.TargetLength);
                }
                Encoding.Unicode.GetBytes(text, reply.AsSpan(header));
                await pipe.WriteAsync(reply);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ArgumentException) { }
        finally { Interlocked.Decrement(ref clients); }
    }
}
