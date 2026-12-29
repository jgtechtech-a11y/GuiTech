using System.Globalization;
using System.IO;
using System.Text;

namespace GuiTech;

/// <summary>Opções principais do menu do OptiScaler, guardadas no OptiScaler.ini da pasta do jogo.</summary>
public sealed record OptiScalerOptions(
    string Dx11Upscaler, string Dx12Upscaler, string VulkanUpscaler,
    string EnableDlssInputs, string EnableXeSSInputs, string EnableFsr2Inputs, string EnableFsr3Inputs, string EnableFfxInputs,
    string FrameGenEnabled, string FgInput, string FgOutput,
    string FramerateLimit, string FgNvngxReplacement);

/// <summary>
/// Lê e grava as opções do menu do OptiScaler (o menu aberto com Insert no jogo) direto no
/// OptiScaler.ini da pasta do jogo. É edição fora do jogo, como o Restore/Save Settings do menu:
/// vale na próxima vez que o jogo abrir. O arquivo tem seções com chaves de mesmo nome
/// (ex.: Enabled em [FrameGen] e em [DLSS]), então a gravação sempre respeita a seção.
/// </summary>
public static class OptiScalerConfig
{
    public const string IniName = "OptiScaler.ini";

    public static readonly string[] TriStates = { "auto", "true", "false" };
    public static readonly string[] Dx11Upscalers = { "auto", "fsr22", "fsr31", "xess", "xess_12", "fsr21_12", "fsr22_12", "ffx_12", "dlss" };
    public static readonly string[] Dx12Upscalers = { "auto", "dlss", "fsr21", "fsr22", "ffx", "xess" };
    public static readonly string[] VulkanUpscalers = { "auto", "fsr21", "fsr22", "ffx", "xess", "fsr21_12", "ffx_12", "dlss" };
    public static readonly string[] FgInputs = { "auto", "nofg", "dlssg", "nvngxfg", "fsrfg", "fsrfg30", "upscaler", "xefg" };
    public static readonly string[] FgOutputs = { "auto", "nofg", "fsrfg", "xefg", "dlssg" };

    public static string IniPath(string gameDir)
        => Path.Combine(Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), IniName);

    /// <summary>Lê o OptiScaler.ini; null quando o arquivo não existe (ANR/OptiScaler não instalado).</summary>
    public static OptiScalerOptions? Read(string gameDir)
    {
        string path = IniPath(gameDir);
        if (!File.Exists(path)) return null;
        var sections = ReadSections(path);
        string G(string section, string key)
            => sections.TryGetValue(section, out var s) && s.TryGetValue(key, out var v) && v.Trim().Length > 0
                ? v.Trim() : "auto";

        return new OptiScalerOptions(
            Dx11Upscaler: G("Upscalers", "Dx11Upscaler").ToLowerInvariant(),
            Dx12Upscaler: G("Upscalers", "Dx12Upscaler").ToLowerInvariant(),
            VulkanUpscaler: G("Upscalers", "VulkanUpscaler").ToLowerInvariant(),
            EnableDlssInputs: NormalizeTri(G("Inputs", "EnableDlssInputs")),
            EnableXeSSInputs: NormalizeTri(G("Inputs", "EnableXeSSInputs")),
            EnableFsr2Inputs: NormalizeTri(G("Inputs", "EnableFsr2Inputs")),
            EnableFsr3Inputs: NormalizeTri(G("Inputs", "EnableFsr3Inputs")),
            EnableFfxInputs: NormalizeTri(G("Inputs", "EnableFfxInputs")),
            FrameGenEnabled: NormalizeTri(G("FrameGen", "Enabled")),
            FgInput: G("FrameGen", "FGInput").ToLowerInvariant(),
            FgOutput: G("FrameGen", "FGOutput").ToLowerInvariant(),
            FramerateLimit: NormalizeLimitRead(G("Framerate", "FramerateLimit")),
            FgNvngxReplacement: G("FrameGen", "FGNvngxReplacement"));
    }

    /// <summary>Grava as opções no OptiScaler.ini, preservando comentários e as demais chaves/seções.</summary>
    public static void Write(string gameDir, OptiScalerOptions o)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Editar ajustes do OptiScaler");
        string path = IniPath(gameDir);
        if (!File.Exists(path))
            throw new InvalidOperationException("OptiScaler.ini não encontrado. Instale o ANR FG antes de ajustar.");

        string dx11 = RequireToken("Dx11Upscaler", o.Dx11Upscaler);
        string dx12 = RequireToken("Dx12Upscaler", o.Dx12Upscaler);
        string vk = RequireToken("VulkanUpscaler", o.VulkanUpscaler);
        string inDlss = RequireChoice("EnableDlssInputs", o.EnableDlssInputs, TriStates);
        string inXess = RequireChoice("EnableXeSSInputs", o.EnableXeSSInputs, TriStates);
        string inFsr2 = RequireChoice("EnableFsr2Inputs", o.EnableFsr2Inputs, TriStates);
        string inFsr3 = RequireChoice("EnableFsr3Inputs", o.EnableFsr3Inputs, TriStates);
        string inFfx = RequireChoice("EnableFfxInputs", o.EnableFfxInputs, TriStates);
        string fgEnabled = RequireChoice("Enabled", o.FrameGenEnabled, TriStates);
        string fgIn = RequireChoice("FGInput", o.FgInput, FgInputs);
        string fgOut = RequireChoice("FGOutput", o.FgOutput, FgOutputs);
        string limit = NormalizeFramerateLimit(o.FramerateLimit);

        var lines = File.ReadAllLines(path).ToList();
        SetIniValue(lines, "Upscalers", "Dx11Upscaler", dx11);
        SetIniValue(lines, "Upscalers", "Dx12Upscaler", dx12);
        SetIniValue(lines, "Upscalers", "VulkanUpscaler", vk);
        SetIniValue(lines, "Inputs", "EnableDlssInputs", inDlss);
        SetIniValue(lines, "Inputs", "EnableXeSSInputs", inXess);
        SetIniValue(lines, "Inputs", "EnableFsr2Inputs", inFsr2);
        SetIniValue(lines, "Inputs", "EnableFsr3Inputs", inFsr3);
        SetIniValue(lines, "Inputs", "EnableFfxInputs", inFfx);
        SetIniValue(lines, "FrameGen", "Enabled", fgEnabled);
        SetIniValue(lines, "FrameGen", "FGInput", fgIn);
        SetIniValue(lines, "FrameGen", "FGOutput", fgOut);
        SetIniValue(lines, "Framerate", "FramerateLimit", limit);
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }

    /// <summary>Liga ou desliga só o Frame Generation sem desinstalar o ANR.</summary>
    /// <remarks>
    /// Quando desliga, grava FGInput=nofg para garantir que o jogo pare de gerar quadros.
    /// Quando liga, grava FGInput=nvngxfg (fonte do ANR FG) e Enabled=auto (como vinha no pacote oficial).
    /// O Enabled não é forçado a true porque o pacote já vem com auto e isso funcionava.
    /// O jogo precisa ser fechado e reaberto para valer.
    /// </remarks>
    public static void SetEnabled(string gameDir, bool enabled)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Editar ajustes do OptiScaler");
        string path = IniPath(gameDir);
        if (!File.Exists(path))
            throw new InvalidOperationException("OptiScaler.ini não encontrado. Instale o ANR FG antes de ajustar.");
        var lines = File.ReadAllLines(path).ToList();
        SetIniValue(lines, "FrameGen", "FGInput", enabled ? "nvngxfg" : "nofg");
        SetIniValue(lines, "FrameGen", "Enabled", enabled ? "auto" : "false");
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }

    public static string NormalizeFramerateLimit(string? value)
    {
        string v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0 || v == "auto") return "auto";
        if (!double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double fps) ||
            double.IsNaN(fps) || double.IsInfinity(fps) || fps < 0 || fps > 10000)
            throw new ArgumentException("FramerateLimit inválido: use auto ou um número de 0 a 10000 (FPS).");
        return fps.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string NormalizeLimitRead(string raw)
    {
        try { return NormalizeFramerateLimit(raw); }
        catch (ArgumentException) { return "auto"; }
    }

    private static string NormalizeTri(string raw)
    {
        string v = raw.Trim().ToLowerInvariant();
        return v switch
        {
            "true" or "1" or "on" or "yes" => "true",
            "false" or "0" or "off" or "no" => "false",
            _ => "auto",
        };
    }

    private static string RequireChoice(string name, string value, string[] allowed)
    {
        string v = (value ?? "").Trim().ToLowerInvariant();
        if (!allowed.Contains(v))
            throw new ArgumentException($"{name} inválido: '{value}'. Use {string.Join(", ", allowed)}.");
        return v;
    }

    private static string RequireToken(string name, string value)
    {
        string v = (value ?? "").Trim().ToLowerInvariant();
        if (v.Length == 0 || v.Length > 64 || !v.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
            throw new ArgumentException($"{name} inválido: '{value}'.");
        return v;
    }

    private static Dictionary<string, Dictionary<string, string>> ReadSections(string path)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        string current = "";
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            if (line.Length > 2 && line[0] == '[' && line[^1] == ']')
            {
                current = line[1..^1].Trim();
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();
            int cut = value.IndexOfAny(new[] { ';', '#' });
            if (cut >= 0) value = value[..cut].Trim();
            if (!sections.TryGetValue(current, out var s))
                sections[current] = s = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            s[key] = value;
        }
        return sections;
    }

    private static void SetIniValue(List<string> lines, string section, string key, string value)
    {
        int header = -1, end = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim();
            if (t.Length > 2 && t[0] == '[' && t[^1] == ']')
            {
                if (header < 0)
                {
                    if (t[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase)) header = i;
                }
                else { end = i; break; }
            }
        }
        if (header >= 0)
        {
            for (int i = header + 1; i < end; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0 || t[0] == ';' || t[0] == '#') continue;
                int eq = t.IndexOf('=');
                if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = $"{key}={value}";
                    return;
                }
            }
            int insertAt = end;
            while (insertAt > header + 1 && string.IsNullOrWhiteSpace(lines[insertAt - 1])) insertAt--;
            lines.Insert(insertAt, $"{key}={value}");
            return;
        }
        lines.Add("");
        lines.Add($"[{section}]");
        lines.Add($"{key}={value}");
    }
}
