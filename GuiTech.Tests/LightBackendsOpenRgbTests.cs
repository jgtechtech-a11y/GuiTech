using System.Net;
using System.Net.Sockets;
using System.Reflection;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// OpenRGB sobre um servidor TCP falso em loopback: a conexão é ligada por reflexão nos campos
/// privados (o handshake completo não é o objeto do teste — o objeto é a serialização dos
/// frames). O que se verifica: nenhum frame é intercalado mesmo com Send (thread de fundo),
/// Acquire e Release (chamador) concorrentes, e o Shutdown não deixa thread escritora viva nem
/// vaza escrita para uma reconexão.
/// </summary>
public sealed class LightBackendsOpenRgbTests
{
    private const uint UpdateLeds = 1050, SetCustomMode = 1100, UpdateMode = 1101;

    private static void SetField(object target, string name, object? value)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
                 .SetValue(target, value);

    private static object? GetField(object target, string name)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target);

    private sealed class FakeServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly object _gate = new();
        private readonly List<byte> _bytes = new();
        private TcpClient? _accepted;
        private readonly CancellationTokenSource _cts = new();

        public FakeServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public int Port { get; }

        public async Task<TcpClient> AcceptAsync()
        {
            _accepted = await _listener.AcceptTcpClientAsync(_cts.Token);
            _ = Task.Run(ReadLoop);
            return _accepted;
        }

        private async Task ReadLoop()
        {
            var stream = _accepted!.GetStream();
            var buf = new byte[8192];
            try
            {
                while (true)
                {
                    int n = await stream.ReadAsync(buf, _cts.Token);
                    if (n <= 0) return;
                    lock (_gate) _bytes.AddRange(buf.AsSpan(0, n).ToArray());
                }
            }
            catch { /* conexão do backend fechada no Shutdown */ }
        }

        public byte[] Snapshot() { lock (_gate) return _bytes.ToArray(); }

        public void Dispose()
        {
            _cts.Cancel();
            try { _accepted?.Dispose(); } catch { }
            _listener.Stop();
            _cts.Dispose();
        }
    }

    private sealed record Frame(uint Type, uint Size);

    /// <summary>
    /// Interpreta o fluxo como frames ORGB. Com strict, qualquer corte/intercalação falha;
    /// sem strict (durante a sondagem), um frame ainda a caminho no fim do buffer só encerra
    /// a leitura — a segmentação do TCP pode fatiar um frame válido.
    /// </summary>
    private static List<Frame> ParseFrames(byte[] data, bool strict = true)
    {
        var frames = new List<Frame>();
        int offset = 0;
        while (offset < data.Length)
        {
            if (data.Length - offset < 16)
            {
                if (strict) Assert.Fail("frame truncado no fim do fluxo");
                break;
            }
            if (strict) Assert.Equal("ORGB"u8.ToArray(), data.AsSpan(offset, 4).ToArray());
            else if (!data.AsSpan(offset, 4).SequenceEqual("ORGB"u8)) break;
            uint type = BitConverter.ToUInt32(data, offset + 8);
            uint size = BitConverter.ToUInt32(data, offset + 12);
            if (data.Length - offset - 16 < size)
            {
                if (strict) Assert.Fail("payload maior que o restante do fluxo");
                break;
            }
            frames.Add(new Frame(type, size));
            offset += 16 + (int)size;
        }
        return frames;
    }

    private static async Task<List<Frame>> WaitForFramesAsync(FakeServer server, Func<List<Frame>, bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        List<Frame> frames = new();
        while (DateTime.UtcNow < deadline)
        {
            frames = ParseFrames(server.Snapshot(), strict: false);
            if (done(frames))
            {
                // Quiescência: espera o fluxo parar de crescer e só então lê em modo estrito.
                int lastLength = server.Snapshot().Length;
                for (int stable = 0; stable < 3;)
                {
                    await Task.Delay(75);
                    int len = server.Snapshot().Length;
                    if (len == lastLength) stable++; else { stable = 0; lastLength = len; }
                }
                return ParseFrames(server.Snapshot());
            }
            await Task.Delay(50);
        }
        return ParseFrames(server.Snapshot());
    }

    private static (OpenRgbBackend Backend, LightDevice Device) Attach(FakeServer server, TcpClient client)
    {
        var backend = new OpenRgbBackend();
        var device = new LightDevice { Backend = backend, Id = "0:Fake", Name = "Fake", LedX = new double[4] };
        var info = new Dictionary<string, (int Index, int ActiveMode, byte[]? ModeBytes)>
        {
            [device.Id] = (0, 1, new byte[] { 1, 2, 3 }),
        };
        SetField(backend, "_info", info);
        SetField(backend, "_ns", client.GetStream());
        return (backend, device);
    }

    [Fact]
    public async Task Escritas_concorrentes_nao_intercalam_frames()
    {
        using var server = new FakeServer();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        await server.AcceptAsync();
        var (backend, device) = Attach(server, client);
        try
        {
            var colors = new (byte, byte, byte)[] { (10, 20, 30), (40, 50, 60), (70, 80, 90), (1, 2, 3) };
            const int sends = 40, acquires = 15, releases = 15;

            var tasks = new List<Task>();
            for (int i = 0; i < sends; i++)
                tasks.Add(Task.Run(() => Assert.Equal(0, backend.Send(device, colors.AsSpan()))));
            for (int i = 0; i < acquires; i++)
                tasks.Add(Task.Run(() => Assert.Equal(0, backend.Acquire(device, exclusive: true))));
            for (int i = 0; i < releases; i++)
                tasks.Add(Task.Run(() => backend.Release(device)));
            await Task.WhenAll(tasks);

            // Espera também a thread de fundo drenar ao menos um frame enfileirado: Acquire/Release
            // são síncronos e chegam antes dela por construção.
            var frames = await WaitForFramesAsync(server, f =>
                f.Count(x => x.Type == SetCustomMode) == acquires &&
                f.Count(x => x.Type == UpdateMode) == releases &&
                f.Count(x => x.Type == UpdateLeds) >= 1);

            Assert.Equal(acquires, frames.Count(x => x.Type == SetCustomMode));
            Assert.Equal(releases, frames.Count(x => x.Type == UpdateMode));
            // Frames enfileirados podem ser descartados se o servidor atrasar (fila limitada);
            // o que não pode acontecer é byte intercalado — ParseFrames já garantiu a leitura limpa.
            Assert.InRange(frames.Count(x => x.Type == UpdateLeds), 1, sends);
        }
        finally { backend.Shutdown(); }
    }

    [Fact]
    public async Task Shutdown_mata_a_thread_escritora_e_reconexao_usa_somente_a_nova()
    {
        using var server1 = new FakeServer();
        using var client1 = new TcpClient();
        await client1.ConnectAsync(IPAddress.Loopback, server1.Port);
        await server1.AcceptAsync();
        var (backend, device) = Attach(server1, client1);
        var colors = new (byte, byte, byte)[] { (9, 9, 9), (8, 8, 8) };

        Assert.Equal(0, backend.Send(device, colors.AsSpan()));
        await WaitForFramesAsync(server1, f => f.Count(x => x.Type == UpdateLeds) >= 1);

        backend.Shutdown();

        Assert.Null(GetField(backend, "_sender")); // nenhuma thread escritora sobreviveu
        Assert.Equal(1, backend.Send(device, colors.AsSpan())); // sem conexão: falha explícita

        // Reconexão em outro servidor: novas escritas vão só para ele, sem frame atrasado da antiga.
        using var server2 = new FakeServer();
        using var client2 = new TcpClient();
        await client2.ConnectAsync(IPAddress.Loopback, server2.Port);
        await server2.AcceptAsync();
        SetField(backend, "_ns", client2.GetStream());
        SetField(backend, "_broken", false);

        Assert.Equal(0, backend.Send(device, colors.AsSpan()));
        var frames = await WaitForFramesAsync(server2, f => f.Count(x => x.Type == UpdateLeds) >= 1);
        Assert.Equal(1, frames.Count(x => x.Type == UpdateLeds));

        backend.Shutdown();
        Assert.Null(GetField(backend, "_sender"));
    }
}
