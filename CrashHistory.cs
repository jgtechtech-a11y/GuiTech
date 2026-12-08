using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace GuiTech;

public enum CrashKind { Shutdown, BlueScreen, Disk, Hardware, Driver }

/// <summary>Um travamento/erro grave encontrado no registro do Windows (ou nos minidumps).</summary>
public sealed record CrashEvent(DateTime When, CrashKind Kind, int EventId, string Provider, string Summary, string Advice)
{
    public string KindText => Kind switch
    {
        CrashKind.BlueScreen => "Tela azul",
        CrashKind.Disk => "Erro no disco",
        CrashKind.Hardware => "Erro de hardware (WHEA)",
        CrashKind.Driver => "Driver de vídeo",
        _ => "Desligamento inesperado",
    };

    public string WhenText => When.Date == DateTime.Today
        ? $"hoje {When:HH:mm}"
        : When.Year == DateTime.Now.Year ? $"{When:dd/MM HH:mm}" : $"{When:dd/MM/yyyy HH:mm}";
}

/// <summary>Resumo dos travamentos dos últimos dias, para a verificação e o cartão "Por que travou".</summary>
public sealed record CrashReport(
    IReadOnlyList<CrashEvent> Events, int BlueScreens, int Shutdowns, int DiskErrors, int Whea, int GpuResets, string? Error)
{
    public int Total => Events.Count;
    public bool Any => Events.Count > 0;

    public string Summary
    {
        get
        {
            if (Error != null) return "Não foi possível ler o histórico do Windows: " + Error;
            if (!Any) return "Nenhuma tela azul, desligamento inesperado, erro de disco ou reinício de driver nos últimos 30 dias.";
            var parts = new List<string>();
            if (BlueScreens > 0) parts.Add($"{BlueScreens} tela(s) azul");
            if (Shutdowns > 0) parts.Add($"{Shutdowns} desligamento(s) inesperado(s)");
            if (DiskErrors > 0) parts.Add($"{DiskErrors} erro(s) de disco");
            if (Whea > 0) parts.Add($"{Whea} erro(s) de hardware (WHEA)");
            if (GpuResets > 0) parts.Add($"{GpuResets} reinício(s) do driver de vídeo");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>O evento mais recente — é o que a verificação cita no item.</summary>
    public CrashEvent? Last => Events.Count == 0 ? null : Events[0];
}

/// <summary>
/// "Por que travou": lê o log de eventos do Windows (Kernel-Power 41, 6008, BugCheck 1001, erros do
/// disco) e os minidumps em C:\Windows\Minidump. Só leitura, nunca altera nada. A leitura é guardada
/// por alguns minutos porque a revisão semanal roda a verificação duas vezes seguidas.
/// </summary>
public static class CrashHistory
{
    private static readonly Regex CodeRx = new(@"0x([0-9A-Fa-f]{8})", RegexOptions.Compiled);
    private static readonly object Gate = new();
    private static CrashReport? _cache;
    private static DateTime _cacheAt = DateTime.MinValue;
    private static int _cacheDays;

    public static CrashReport Read(int days = 30)
    {
        lock (Gate)
        {
            if (_cache != null && _cacheDays == days && (DateTime.Now - _cacheAt).TotalMinutes < 5)
                return _cache;
        }

        var report = ReadCore(days);
        lock (Gate)
        {
            _cache = report;
            _cacheAt = DateTime.Now;
            _cacheDays = days;
        }
        return report;
    }

    /// <summary>Limpa o cache — usado pelos testes e quando o usuário pede para analisar de novo.</summary>
    public static void Invalidate()
    {
        lock (Gate)
        {
            _cache = null;
            _cacheAt = DateTime.MinValue;
        }
    }

    private static CrashReport ReadCore(int days)
    {
        DateTime since = DateTime.Now.AddDays(-Math.Abs(days));
        string t = since.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
        var events = new List<CrashEvent>();
        int blue = 0, whea = 0, gpuResets = 0;
        string? error = null;

        string Xpath(string condition) => $"*[System[({condition}) and TimeCreated[@SystemTime>='{t}']]]";

        // Telas azuis: 1001 (WER-SystemErrorReporting) e os minidumps.
        try
        {
            var list = Query(Xpath("Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001"), 20);
            foreach (var raw in list)
            {
                uint? code = BugCheckCode(raw.Message);
                string name = code is uint c ? BugCheckName(c) : "código não informado";
                string summary = code is uint c2 ? $"Código 0x{c2:X8} · {name}" : FirstLine(raw.Message, 140);
                events.Add(new CrashEvent(raw.When, CrashKind.BlueScreen, raw.Id, raw.Provider,
                    summary, BugCheckAdvice(code)));
                blue++;
            }
        }
        catch (Exception ex) { error ??= ex.Message; }

        // Minidumps que não têm um evento 1001 correspondente (evita contar a mesma tela azul duas vezes).
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
            if (Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.dmp").Take(200))
                {
                    var when = File.GetLastWriteTime(file);
                    if (when < since) continue;
                    if (events.Any(e => e.Kind == CrashKind.BlueScreen && Math.Abs((e.When - when).TotalMinutes) <= 10))
                        continue;
                    events.Add(new CrashEvent(when, CrashKind.BlueScreen, 0, "Minidump",
                        "Relatório de tela azul: " + Path.GetFileName(file),
                        "Abra o arquivo com o WinDbg/BlueScreenView para ver o driver, ou peça ajuda com o código do erro."));
                    blue++;
                }
            }
        }
        catch { /* pasta protegida/sem permissão: o evento 1001 já conta a tela azul */ }

        // Desligamentos inesperados: Kernel-Power 41 e EventLog 6008.
        try
        {
            var list = Query(Xpath("(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or " +
                                   "(Provider[@Name='EventLog'] and EventID=6008)"), 20);
            foreach (var raw in list)
            {
                string summary = raw.Id == 6008
                    ? "O Windows registrou um desligamento inesperado."
                    : "O PC reiniciou sem desligar corretamente (queda de energia, travamento ou botão segurado).";
                events.Add(new CrashEvent(raw.When, CrashKind.Shutdown, raw.Id, raw.Provider, summary,
                    "Confira a fonte e o cabo de força, a temperatura e se o botão não foi segurado. " +
                    "Se repetir sem motivo, rode o teste de estabilidade e verifique a fonte."));
            }
        }
        catch (Exception ex) { error ??= ex.Message; }

        // Erros de disco: eventos do driver "disk" e corrupção do NTFS. O NTFS 98 é informativo
        // ("volume íntegro") e não pode entrar — assustaria o usuário sem motivo.
        try
        {
            var list = Query(Xpath("(Provider[@Name='disk'] and (EventID=7 or EventID=11 or EventID=51 or EventID=153)) or " +
                                   "(Provider[@Name='Microsoft-Windows-Ntfs'] and EventID=55)"), 30);
            foreach (var raw in list)
            {
                events.Add(new CrashEvent(raw.When, CrashKind.Disk, raw.Id, raw.Provider,
                    $"{raw.Provider} {raw.Id} · {FirstLine(raw.Message, 140)}",
                    "O disco relatou erro: faça backup agora e confira a saúde S.M.A.R.T. na página Discos. " +
                    "Se o disco estiver saudável, rode CHKDSK (reparar)."));
            }
        }
        catch (Exception ex) { error ??= ex.Message; }

        // WHEA: erros de hardware (CPU/RAM/PCIe). Só Critical/Error/Warning: evento informativo
        // do provedor não é falha de hardware. Conta todos, mas mostra só o mais recente.
        try
        {
            var list = Query(Xpath("Provider[@Name='Microsoft-Windows-WHEA-Logger']"), 200)
                .Where(e => IsHardwareErrorEvent(e.Provider, e.Id, e.Level)).ToList();
            whea = list.Count;
            if (list.Count > 0)
            {
                var raw = list[0];
                events.Add(new CrashEvent(raw.When, CrashKind.Hardware, raw.Id, raw.Provider,
                    $"{list.Count} erro(s) de hardware (WHEA) · último: {FirstLine(raw.Message, 120)}",
                    "Erro de hardware: tire o overclock/XMP, confira temperatura e fonte. Se repetir, teste a memória."));
            }
        }
        catch (Exception ex) { error ??= ex.Message; }

        // Reinícios do driver de vídeo (TDR): custam o jogo e indicam driver/overclock instável.
        // O filtro real (EventID + nível) fica em IsGpuResetEvent: o provedor AMD registra muita
        // mensagem informativa que não é falha nenhuma.
        try
        {
            var list = Query(Xpath("(Provider[@Name='Display'] and EventID=4101) or " +
                                   "(Provider[@Name='nvlddmkm'] and (EventID=13 or EventID=153)) or " +
                                   "Provider[@Name='amdkmdag']"), 200)
                .Where(e => IsGpuResetEvent(e.Provider, e.Id, e.Level)).ToList();
            gpuResets = list.Count;
            if (list.Count > 0)
            {
                var raw = list[0];
                events.Add(new CrashEvent(raw.When, CrashKind.Driver, raw.Id, raw.Provider,
                    $"{list.Count} reinício(s) do driver de vídeo · último: {FirstLine(raw.Message, 120)}",
                    "O driver de vídeo travou e o Windows o reiniciou. Reinstale o driver da placa e teste sem overclock."));
            }
        }
        catch (Exception ex) { error ??= ex.Message; }

        // O mesmo erro pode ser registrado em rajada (ex.: vários eventos de disco no mesmo segundo):
        // eventos equivalentes em até 2 minutos viram um incidente. Desligamento 41 + 6008 do mesmo
        // episódio conta uma vez só.
        var collapsed = new List<(CrashEvent Event, int Count)>();
        foreach (var e in events.OrderBy(e => e.When))
        {
            int idx = collapsed.FindLastIndex(g =>
                g.Event.Kind == e.Kind && (e.When - g.Event.When).TotalMinutes <= 2 &&
                (e.Kind == CrashKind.Shutdown ||
                 (g.Event.EventId == e.EventId && g.Event.Summary == e.Summary)));

            if (idx >= 0)
            {
                if (e.Kind == CrashKind.Shutdown)
                {
                    // Prefere o Kernel-Power 41 (mais específico) ao 6008; é o mesmo desligamento.
                    if (e.EventId == 41 && collapsed[idx].Event.EventId != 41)
                        collapsed[idx] = (e, collapsed[idx].Count);
                }
                else collapsed[idx] = (collapsed[idx].Event, collapsed[idx].Count + 1);
            }
            else collapsed.Add((e, 1));
        }

        var listOut = collapsed
            .Select(g => g.Count > 1 ? g.Event with { Summary = $"{g.Event.Summary} ({g.Count}×)" } : g.Event)
            .OrderByDescending(e => e.When)
            .Take(20)
            .ToList();

        int shutdownCount = collapsed.Count(g => g.Event.Kind == CrashKind.Shutdown);
        int diskCount = collapsed.Count(g => g.Event.Kind == CrashKind.Disk);
        return new CrashReport(listOut, blue, shutdownCount, diskCount, whea, gpuResets, error);
    }

    private sealed record RawEvent(DateTime When, int Id, string Provider, string Message, int Level);

    private static List<RawEvent> Query(string xpath, int max)
    {
        var list = new List<RawEvent>();
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath) { ReverseDirection = true });
        for (EventRecord? rec = reader.ReadEvent(); rec != null && list.Count < max; rec = reader.ReadEvent())
        {
            using (rec)
            {
                string message = "";
                try { message = rec.FormatDescription() ?? ""; } catch { }
                list.Add(new RawEvent(rec.TimeCreated ?? DateTime.MinValue, rec.Id, rec.ProviderName ?? "", message, rec.Level ?? 4));
            }
        }
        return list;
    }

    // Níveis do log de eventos do Windows: 1 = Critical, 2 = Error, 3 = Warning, 4 = Information, 5 = Verbose.
    private static bool IsErrorLevel(int level) => level <= 2;
    private static bool IsWarningOrWorse(int level) => level <= 3;

    /// <summary>
    /// O evento representa de fato uma falha/reinicialização do driver de vídeo?
    /// Incluídos: Display 4101 (TDR clássico "o driver parou de responder e se recuperou"),
    /// nvlddmkm 13 e 153 (TDR da NVIDIA) e amdkmdag 4101 (mesmo TDR pelo provedor AMD).
    /// O provedor AMD também entra quando o evento é Critical/Error: são falhas do driver.
    /// Excluídos: qualquer evento Information/Verbose do amdkmdag (inicialização, PnP, telemetria),
    /// que antes inflava a contagem de "reinícios" sem ser falha.
    /// </summary>
    public static bool IsGpuResetEvent(string provider, int eventId, int level)
    {
        if (string.Equals(provider, "Display", StringComparison.OrdinalIgnoreCase))
            return eventId == 4101;
        if (string.Equals(provider, "nvlddmkm", StringComparison.OrdinalIgnoreCase))
            return eventId is 13 or 153;
        if (string.Equals(provider, "amdkmdag", StringComparison.OrdinalIgnoreCase))
            return eventId == 4101 || IsErrorLevel(level);
        return false;
    }

    /// <summary>
    /// WHEA conta como erro de hardware só em Critical/Error/Warning. Information/Verbose do
    /// provedor não é falha comprovada de CPU/RAM/PCIe e fica de fora.
    /// </summary>
    public static bool IsHardwareErrorEvent(string provider, int eventId, int level) =>
        string.Equals(provider, "Microsoft-Windows-WHEA-Logger", StringComparison.OrdinalIgnoreCase)
        && IsWarningOrWorse(level);

    private static string FirstLine(string text, int max)
    {
        string line = (text ?? "").Replace("\r", "").Split('\n').FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? "";
        if (line.Length == 0) return "sem detalhes";
        return line.Length <= max ? line : line[..(max - 1)] + "…";
    }

    /// <summary>Código do BugCheck (ex.: 0x00000124) no texto do evento 1001.</summary>
    public static uint? BugCheckCode(string? message)
    {
        var m = CodeRx.Match(message ?? "");
        return m.Success && uint.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
            ? code : null;
    }

    private static readonly Dictionary<uint, string> BugChecks = new()
    {
        [0x0A] = "IRQL_NOT_LESS_OR_EQUAL",
        [0x1A] = "MEMORY_MANAGEMENT",
        [0x1E] = "KMODE_EXCEPTION_NOT_HANDLED",
        [0x3B] = "SYSTEM_SERVICE_EXCEPTION",
        [0x4E] = "PFN_LIST_CORRUPT",
        [0x50] = "PAGE_FAULT_IN_NONPAGED_AREA",
        [0x7E] = "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED",
        [0x9F] = "DRIVER_POWER_STATE_FAILURE",
        [0xC2] = "BAD_POOL_CALLER",
        [0xC4] = "DRIVER_VERIFIER_DETECTED_VIOLATION",
        [0xD1] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL",
        [0xEF] = "CRITICAL_PROCESS_DIED",
        [0x101] = "CLOCK_WATCHDOG_TIMEOUT",
        [0x116] = "VIDEO_TDR_FAILURE",
        [0x124] = "WHEA_UNCORRECTABLE_ERROR",
        [0x133] = "DPC_WATCHDOG_VIOLATION",
        [0x139] = "KERNEL_SECURITY_CHECK_FAILURE",
        [0x154] = "UNEXPECTED_STORE_EXCEPTION",
    };

    public static string BugCheckName(uint code) =>
        BugChecks.TryGetValue(code, out var name) ? name : "código desconhecido";

    public static string BugCheckAdvice(uint? code)
    {
        if (code is not uint c) return "Atualize os drivers (principalmente vídeo e chipset) e rode o teste de estabilidade.";
        return c switch
        {
            0x116 => "O driver de vídeo parou de responder. Reinstale o driver da placa e teste sem overclock.",
            0x124 or 0x101 or 0x133 => "Sinal de hardware/clock instável: remova o overclock, confira a temperatura e teste a memória RAM.",
            0x1A or 0x4E or 0x50 or 0xD1 or 0x3B or 0x7E or 0x1E or 0x139 =>
                "Pode ser driver ou memória: atualize os drivers, rode o teste de memória e confira o disco.",
            0xEF or 0xC2 or 0xC4 =>
                "Arquivo de sistema ou driver instável: rode SFC/DISM e confira a saúde do disco.",
            0x9F => "Um driver não voltou da suspensão: atualize chipset/rede e desative a inicialização rápida.",
            _ => "Anote o código, atualize os drivers e rode o teste de estabilidade. Se repetir, verifique RAM e disco.",
        };
    }
}
