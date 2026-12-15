using System.Diagnostics;
using System.Management;
using System.Runtime;
using System.Runtime.InteropServices;

namespace GuiTech;

/// <summary>Gera carga sintética de CPU (todos os threads) e/ou RAM (escrita + verificação).</summary>
public sealed class StressTester
{
    private CancellationTokenSource? _cts;
    private readonly List<Thread> _threads = new();
    private long _memErrors;
    private long _memPasses;
    private long _allocated;

    public bool Running => _cts != null;
    public long MemoryErrors => Interlocked.Read(ref _memErrors);
    public long MemoryPasses => Interlocked.Read(ref _memPasses);
    public long MemoryAllocatedBytes => Interlocked.Read(ref _allocated);

    /// <param name="cpu">Carga em todos os processadores lógicos.</param>
    /// <param name="ram">Aloca uma fração da RAM livre e grava/verifica padrões continuamente.</param>
    /// <param name="ramFraction">Fração da memória livre a usar (0.1 a 0.9).</param>
    public void Start(bool cpu, bool ram, double ramFraction = 0.6)
    {
        if (Running) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        Interlocked.Exchange(ref _memErrors, 0);
        Interlocked.Exchange(ref _memPasses, 0);
        Interlocked.Exchange(ref _allocated, 0);

        int cpuThreads = Environment.ProcessorCount;
        // Com RAM ativa, reserva um thread para o worker de memória.
        if (cpu && ram && cpuThreads > 1) cpuThreads--;

        if (cpu)
            for (int i = 0; i < cpuThreads; i++)
            {
                int seed = i;
                StartThread(() => CpuWorker(token, seed), $"Stress CPU {seed}");
            }

        if (ram)
        {
            long bytes = (long)(FreePhysicalMemory() * Math.Clamp(ramFraction, 0.1, 0.9));
            StartThread(() => RamWorker(token, bytes), "Stress RAM");
        }
    }

    /// <summary>Só sinaliza o cancelamento (não bloqueia). Quem chama na interface deve aguardar o
    /// encerramento com <see cref="Stop"/> fora da thread da janela.</summary>
    public void Cancel() => _cts?.Cancel();

    /// <summary>Cancela e aguarda os workers até um prazo global. Retorna true só se todos terminaram:
    /// false significa carga e RAM ainda vivas — a interface não pode anunciar "parado" nesse caso.</summary>
    public bool Stop(TimeSpan? timeout = null)
    {
        var cts = _cts;
        if (cts == null) return true;
        cts.Cancel();

        // Prazo global (não por thread) para o chamador nunca ficar preso somando esperas.
        // Antes eram 2 s e o CTS era descartado mesmo se um worker continuasse vivo (um bloco
        // de 128 MB pode demorar mais que isso). Agora só encerra de verdade quando todos saírem,
        // mas quem não saiu continua registrado para a próxima tentativa.
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        bool allStopped = true;
        var alive = new List<Thread>();
        foreach (var t in _threads)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero || !t.Join(remaining)) { allStopped = false; alive.Add(t); }
        }
        _threads.Clear();
        _threads.AddRange(alive);

        if (!allStopped) return false;

        cts.Dispose();
        _cts = null;
        ReleaseMemory();
        return true;
    }

    /// <summary>
    /// Devolve ao Windows a RAM usada pelo teste. Os blocos são arrays grandes (LOH): o GC libera
    /// os objetos, mas as páginas continuam na memória de trabalho do processo e o Windows segue
    /// mostrando o uso alto. Compactar o LOH e podar o working set faz o uso cair na hora.
    /// </summary>
    private static void ReleaseMemory()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
        }
        catch { /* nunca deixar o Stop falhar por causa da limpeza */ }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr min, IntPtr max);

    private void StartThread(ThreadStart body, string name)
    {
        // BelowNormal mantém a interface responsiva sem reduzir a carga (núcleos continuam a 100%).
        var t = new Thread(body) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        _threads.Add(t);
        t.Start();
    }

    private static void CpuWorker(CancellationToken token, int seed)
    {
        // Mistura ponto flutuante (FMA/sqrt/sin) e inteiros sobre um buffer que cabe no cache L1/L2.
        var buf = new double[4096];
        for (int i = 0; i < buf.Length; i++) buf[i] = i + seed + 1;
        ulong x = (ulong)(seed + 1) * 0x9E3779B97F4A7C15UL;

        while (!token.IsCancellationRequested)
        {
            for (int rep = 0; rep < 64; rep++)
            {
                for (int i = 0; i < buf.Length; i++)
                {
                    double v = buf[i];
                    v = Math.FusedMultiplyAdd(v, 1.0000001, 0.5);
                    v = Math.Sqrt(v * v + 1.0) + Math.Sin(v) * 1e-3;
                    buf[i] = v > 1e12 ? i + 1 : v;

                    x ^= x << 13; x ^= x >> 7; x ^= x << 17;
                }
            }
            if (x == 0) buf[0] = 0; // evita que o JIT elimine o cálculo inteiro
        }
    }

    private void RamWorker(CancellationToken token, long totalBytes)
    {
        const int chunkLongs = 16 * 1024 * 1024; // 128 MB por bloco
        var chunks = new List<long[]>();
        try
        {
            long allocated = 0;
            try
            {
                while (allocated + chunkLongs * 8L <= totalBytes && !token.IsCancellationRequested)
                {
                    chunks.Add(new long[chunkLongs]);
                    allocated += chunkLongs * 8L;
                }
            }
            catch (OutOfMemoryException)
            {
                // Segue com o que conseguiu alocar.
            }
            Interlocked.Exchange(ref _allocated, allocated);
            if (chunks.Count == 0) return;

            ulong pass = 0;
            while (!token.IsCancellationRequested)
            {
                pass++;
                long pattern = unchecked((long)(pass * 0x9E3779B97F4A7C15UL));
                foreach (var c in chunks)
                {
                    for (int i = 0; i < c.Length; i++) c[i] = pattern ^ i;
                    if (token.IsCancellationRequested) return;
                }
                foreach (var c in chunks)
                {
                    long errs = 0;
                    for (int i = 0; i < c.Length; i++)
                        if (c[i] != (pattern ^ i)) errs++;
                    if (errs > 0) Interlocked.Add(ref _memErrors, errs);
                    if (token.IsCancellationRequested) return;
                }
                Interlocked.Increment(ref _memPasses);
            }
        }
        finally
        {
            chunks.Clear();
        }
    }

    private static long FreePhysicalMemory()
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT FreePhysicalMemory FROM Win32_OperatingSystem");
            using var results = s.Get();
            foreach (ManagementObject mo in results)
                using (mo)
                    return Convert.ToInt64(mo["FreePhysicalMemory"]) * 1024; // vem em KB
        }
        catch { }
        return 1L << 30;
    }
}
