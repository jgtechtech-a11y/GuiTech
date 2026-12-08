namespace GuiTech;

/// <summary>Nota de uma parte do PC (0–100), com o motivo em uma linha.</summary>
public sealed record PcScorePart(string Name, int Score, string Detail)
{
    public string Label => $"{Name} {Score}";
}

/// <summary>Resultado da nota do PC: peças, média e veredito.</summary>
public sealed class PcScoreResult
{
    public List<PcScorePart> Parts { get; } = new();
    public int Overall { get; init; }
    public string Verdict { get; init; } = "";

    /// <summary>Quantas das 4 áreas (memória, armazenamento, temperatura, sistema) foram medidas de verdade.</summary>
    public int MeasuredGroups { get; init; }

    /// <summary>Com menos de 2 áreas medidas não dá para dar nota: a avaliação é inconclusiva.</summary>
    public bool HasEnoughData => MeasuredGroups >= 2;

    public string CoverageText => HasEnoughData
        ? $"{MeasuredGroups} de 4 áreas medidas"
        : MeasuredGroups == 0
            ? "nenhuma área foi medida — avaliação inconclusiva"
            : "só 1 de 4 áreas medidas — avaliação inconclusiva";

    public string Headline => HasEnoughData ? $"{Overall}/100 · {Verdict}" : CoverageText;
    public PcScorePart? Weakest => Parts.Count == 0 ? null : Parts.MinBy(p => p.Score);
}

/// <summary>Tudo o que a nota precisa, em números. O que não foi lido fica nulo e não entra na conta.</summary>
public sealed record PcScoreInput
{
    public double? MemoryUsed { get; init; }
    public long? CacheBytes { get; init; }
    public double? SystemFreeRatio { get; init; }
    public bool DiskHealthKnown { get; init; }
    public int DiskAlerts { get; init; }
    public int ProblemDevices { get; init; }
    public int StartupEnabled { get; init; }
    public int StartupBroken { get; init; }
    public int BackgroundApps { get; init; }
    public float? CpuTemp { get; init; }
    public float? GpuTemp { get; init; }
    public bool RebootPending { get; init; }
    public int Whea { get; init; }
    public int GpuResets { get; init; }

    /// <summary>
    /// Os dados de sistema (inicialização, dispositivos, segundo plano, travamentos) foram realmente
    /// lidos? Sem isso a área não entra: ausência de dados não pode virar "PC saudável".
    /// </summary>
    public bool SystemDataKnown { get; init; }
}

/// <summary>
/// Nota do PC (0–100) usada na Visão geral. É só leitura: as fórmulas abaixo são puras e
/// testáveis, sem tocar no sistema. O pior componente puxa a média para baixo — a ideia é
/// mostrar rápido onde o PC está perdendo pontos, não dar uma nota "bonita".
/// </summary>
public static class PcScore
{
    public static int FromMemory(double used)
    {
        used = Math.Clamp(used, 0, 1);
        if (used <= 0.50) return 100;
        if (used <= 0.90) return Round(100 - (used - 0.50) / 0.40 * 45); // 50% = 100 · 90% = 55
        return Round(55 - (used - 0.90) / 0.10 * 35);                    // 100% = 20
    }

    public static int FromCache(long bytes)
    {
        double gb = Math.Max(0, bytes) / 1073741824.0;
        if (gb <= 0.5) return 100;
        if (gb <= 2) return Round(100 - (gb - 0.5) / 1.5 * 10);   // 2 GB = 90
        if (gb <= 5) return Round(90 - (gb - 2) / 3 * 12);        // 5 GB = 78
        if (gb <= 10) return Round(78 - (gb - 5) / 5 * 16);       // 10 GB = 62
        if (gb <= 20) return Round(62 - (gb - 10) / 10 * 17);     // 20 GB = 45
        if (gb <= 40) return Round(45 - (gb - 20) / 20 * 20);     // 40 GB = 25
        return 15;
    }

    public static int FromDiskFree(double free)
    {
        free = Math.Clamp(free, 0, 1);
        if (free >= 0.25) return 100;
        if (free >= 0.10) return Round(70 + (free - 0.10) / 0.15 * 30); // 10% = 70 · 25% = 100
        if (free >= 0.05) return Round(45 + (free - 0.05) / 0.05 * 25); // 5% = 45
        return Round(Math.Max(10, free / 0.05 * 45));                   // 0% = 10
    }

    public static int FromDiskHealth(int alerts) => alerts <= 0 ? 100 : alerts == 1 ? 40 : 20;

    public static int FromCpuTemp(float? temp)
    {
        if (temp is not float t || t <= 0) return 100;
        if (t <= 70) return 100;
        if (t <= 80) return Round(100 - (t - 70) / 10 * 15); // 80 °C = 85
        if (t <= 90) return Round(85 - (t - 80) / 10 * 25);  // 90 °C = 60
        if (t <= 100) return Round(60 - (t - 90) / 10 * 35); // 100 °C = 25
        return 10;
    }

    public static int FromGpuTemp(float? temp)
    {
        if (temp is not float t || t <= 0) return 100;
        if (t <= 75) return 100;
        if (t <= 85) return Round(100 - (t - 75) / 10 * 20); // 85 °C = 80
        if (t <= 95) return Round(80 - (t - 85) / 10 * 35);  // 95 °C = 45
        if (t <= 105) return Round(45 - (t - 95) / 10 * 30); // 105 °C = 15
        return 5;
    }

    public static string VerdictFor(int score) => score switch
    {
        >= 90 => "Excelente",
        >= 78 => "Bom",
        >= 62 => "Dá para melhorar",
        >= 45 => "Precisa de atenção",
        _ => "Crítico",
    };

    public static PcScoreResult Evaluate(PcScoreInput input)
    {
        var parts = new List<PcScorePart>();

        if (input.MemoryUsed is double mem)
            parts.Add(new PcScorePart("Memória", FromMemory(mem), $"{mem:P0} da RAM em uso"));

        var storage = new List<(int Score, string Detail)>();
        if (input.DiskHealthKnown)
            storage.Add((FromDiskHealth(input.DiskAlerts),
                input.DiskAlerts <= 0 ? "S.M.A.R.T. sem alertas" : $"{input.DiskAlerts} disco(s) com alerta"));
        if (input.SystemFreeRatio is double free)
            storage.Add((FromDiskFree(free), $"{free:P0} livre no disco do Windows"));
        if (input.CacheBytes is long cache)
            storage.Add((FromCache(cache), $"{CleanTarget.Format(cache)} em cache/temporários"));
        if (storage.Count > 0)
            parts.Add(new PcScorePart("Armazenamento", storage.Min(x => x.Score),
                string.Join(" · ", storage.Select(x => x.Detail))));

        var temps = new List<(int Score, string Detail)>();
        if (input.CpuTemp is float cpu && cpu > 0) temps.Add((FromCpuTemp(cpu), $"CPU {cpu:0} °C"));
        if (input.GpuTemp is float gpu && gpu > 0) temps.Add((FromGpuTemp(gpu), $"GPU {gpu:0} °C"));
        if (temps.Count > 0)
            parts.Add(new PcScorePart("Temperatura", temps.Min(x => x.Score),
                string.Join(" · ", temps.Select(x => x.Detail))));

        if (input.SystemDataKnown)
        {
            int system = 100;
            var issues = new List<string>();
            if (input.StartupBroken > 0)
            {
                system -= Math.Min(30, 15 * input.StartupBroken);
                issues.Add($"{input.StartupBroken} entrada(s) quebrada(s) na inicialização");
            }
            if (input.StartupEnabled > 8)
            {
                system -= Math.Min(20, (input.StartupEnabled - 8) * 3);
                issues.Add($"{input.StartupEnabled} programas abrem com o Windows");
            }
            if (input.ProblemDevices > 0)
            {
                system -= Math.Min(30, 10 * input.ProblemDevices);
                issues.Add($"{input.ProblemDevices} dispositivo(s) sem driver");
            }
            if (input.RebootPending)
            {
                system -= 10;
                issues.Add("reinício pendente");
            }
            if (input.Whea > 0)
            {
                system -= Math.Min(30, 15 * input.Whea);
                issues.Add($"{input.Whea} erro(s) WHEA");
            }
            if (input.GpuResets > 0)
            {
                system -= Math.Min(20, 10 * input.GpuResets);
                issues.Add($"{input.GpuResets} reinício(s) do driver de vídeo");
            }
            if (input.BackgroundApps > 4)
            {
                system -= Math.Min(20, (input.BackgroundApps - 4) * 5);
                issues.Add($"{input.BackgroundApps} programas em segundo plano");
            }
            system = Math.Clamp(system, 10, 100);
            parts.Add(new PcScorePart("Sistema", system,
                issues.Count == 0 ? "Sem erros recentes e drivers em ordem" : string.Join(" · ", issues)));
        }

        int overall = parts.Count == 0 ? 0 : Round(parts.Average(p => p.Score));
        var result = new PcScoreResult
        {
            Overall = Math.Clamp(overall, 0, 100),
            MeasuredGroups = parts.Count,
            Verdict = parts.Count >= 2 ? VerdictFor(overall) : "Avaliação inconclusiva",
        };
        result.Parts.AddRange(parts);
        return result;
    }

    private static int Round(double value) => (int)Math.Round(value);
}
