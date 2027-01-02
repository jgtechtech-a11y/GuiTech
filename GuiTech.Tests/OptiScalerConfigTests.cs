using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Leitura/gravação do OptiScaler.ini (opções do menu do Insert) respeitando seções e comentários.</summary>
public sealed class OptiScalerConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "GuiTechTests", "opti-" + Guid.NewGuid().ToString("N"));

    public OptiScalerConfigTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private const string SampleIni =
        "; arquivo de exemplo\n" +
        "[Upscalers]\n" +
        "Dx11Upscaler=auto\n" +
        "Dx12Upscaler=dlss\n" +
        "VulkanUpscaler=auto\n\n" +
        "[FrameGen]\n" +
        "; comentario do FrameGen\n" +
        "Enabled=auto\n" +
        "FGInput=nvngxfg\n" +
        "FGOutput=auto\n" +
        "FGNvngxReplacement=Apex Neural Rendering FG\n\n" +
        "[Inputs]\n" +
        "EnableDlssInputs=auto\n" +
        "EnableXeSSInputs=false\n" +
        "EnableFsr2Inputs=false\n" +
        "EnableFsr3Inputs=false\n" +
        "EnableFfxInputs=false\n\n" +
        "[Framerate]\n" +
        "FramerateLimit=auto\n\n" +
        "[DLSS]\n" +
        "Enabled=auto\n" +
        "OutraChave=42\n";

    [Fact]
    public void Le_opcoes_do_ini_por_secao()
    {
        File.WriteAllText(OptiScalerConfig.IniPath(_dir), SampleIni);

        var o = OptiScalerConfig.Read(_dir);

        Assert.NotNull(o);
        Assert.Equal("auto", o!.Dx11Upscaler);
        Assert.Equal("dlss", o.Dx12Upscaler);
        Assert.Equal("auto", o.VulkanUpscaler);
        Assert.Equal("auto", o.EnableDlssInputs);
        Assert.Equal("false", o.EnableXeSSInputs);
        Assert.Equal("auto", o.FrameGenEnabled); // [FrameGen] Enabled, não [DLSS] Enabled
        Assert.Equal("nvngxfg", o.FgInput);
        Assert.Equal("auto", o.FgOutput);
        Assert.Equal("auto", o.FramerateLimit);
        Assert.Equal("Apex Neural Rendering FG", o.FgNvngxReplacement);
    }

    [Fact]
    public void Grava_respeitando_secao_e_preservando_o_resto()
    {
        string ini = OptiScalerConfig.IniPath(_dir);
        File.WriteAllText(ini, SampleIni);

        OptiScalerConfig.Write(_dir, new OptiScalerOptions(
            "fsr22", "fsr21", "xess",
            "true", "true", "true", "true", "true",
            "true", "dlssg", "fsrfg",
            "59,94", ""));

        var o = OptiScalerConfig.Read(_dir)!;
        Assert.Equal("fsr22", o.Dx11Upscaler);
        Assert.Equal("fsr21", o.Dx12Upscaler);
        Assert.Equal("xess", o.VulkanUpscaler);
        Assert.Equal("true", o.EnableDlssInputs);
        Assert.Equal("true", o.EnableXeSSInputs);
        Assert.Equal("true", o.EnableFsr2Inputs);
        Assert.Equal("true", o.EnableFsr3Inputs);
        Assert.Equal("true", o.EnableFfxInputs);
        Assert.Equal("true", o.FrameGenEnabled);
        Assert.Equal("dlssg", o.FgInput);
        Assert.Equal("fsrfg", o.FgOutput);
        Assert.Equal("59.94", o.FramerateLimit);

        string text = File.ReadAllText(ini);
        Assert.Contains("; arquivo de exemplo", text);
        Assert.Contains("; comentario do FrameGen", text);
        Assert.Contains("FGNvngxReplacement=Apex Neural Rendering FG", text); // não alterado
        // A chave Enabled de [DLSS] não pode ter sido tocada.
        int dlss = text.IndexOf("[DLSS]", StringComparison.Ordinal);
        Assert.True(dlss > 0);
        Assert.Contains("Enabled=auto", text[dlss..]);
    }

    [Fact]
    public void Chave_ausente_e_adicionada_na_secao_certa()
    {
        string ini = OptiScalerConfig.IniPath(_dir);
        File.WriteAllText(ini, SampleIni.Replace("FramerateLimit=auto\n", ""));

        OptiScalerConfig.Write(_dir, OptiScalerConfig.Read(_dir)! with { FramerateLimit = "120" });

        string text = File.ReadAllText(ini);
        int framerate = text.IndexOf("[Framerate]", StringComparison.Ordinal);
        int dlss = text.IndexOf("[DLSS]", StringComparison.Ordinal);
        int key = text.IndexOf("FramerateLimit=120", StringComparison.Ordinal);
        Assert.True(framerate >= 0 && key > framerate && key < dlss);
        Assert.Equal("120", OptiScalerConfig.Read(_dir)!.FramerateLimit);
    }

    [Fact]
    public void Valores_invalidos_sao_rejeitados_sem_alterar_o_arquivo()
    {
        string ini = OptiScalerConfig.IniPath(_dir);
        File.WriteAllText(ini, SampleIni);
        var ok = OptiScalerConfig.Read(_dir)!;

        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { FgInput = "invalido" }));
        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { FgOutput = "dlssx" }));
        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { FrameGenEnabled = "talvez" }));
        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { EnableDlssInputs = "sim" }));
        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { Dx12Upscaler = "dlss;rm" }));
        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { FramerateLimit = "-5" }));
        Assert.Throws<ArgumentException>(() => OptiScalerConfig.Write(_dir, ok with { FramerateLimit = "abc" }));
        Assert.Equal(SampleIni, File.ReadAllText(ini));
    }

    [Fact]
    public void Sem_ini_nao_le_e_nao_grava()
    {
        Assert.Null(OptiScalerConfig.Read(_dir));
        Assert.Throws<InvalidOperationException>(() => OptiScalerConfig.Write(_dir, new OptiScalerOptions(
            "auto", "auto", "auto", "auto", "auto", "auto", "auto", "auto", "auto", "auto", "auto", "auto", "")));
    }

    [Fact]
    public void SetEnabled_altera_somente_a_chave_Enabled_de_FrameGen()
    {
        string ini = OptiScalerConfig.IniPath(_dir);
        File.WriteAllText(ini, SampleIni);

        OptiScalerConfig.SetEnabled(_dir, true);
        Assert.Equal("auto", OptiScalerConfig.Read(_dir)!.FrameGenEnabled);

        OptiScalerConfig.SetEnabled(_dir, false);
        var off = OptiScalerConfig.Read(_dir)!;
        Assert.Equal("false", off.FrameGenEnabled);
        Assert.Equal("nvngxfg", off.FgInput); // preserva a fonte configurada

        OptiScalerConfig.SetEnabled(_dir, true);
        var on = OptiScalerConfig.Read(_dir)!;
        Assert.Equal("auto", on.FrameGenEnabled);
        Assert.Equal("nvngxfg", on.FgInput);

        // O resto do arquivo fica intacto.
        string text = File.ReadAllText(ini);
        Assert.Contains("; arquivo de exemplo", text);
        Assert.Contains("FGNvngxReplacement=Apex Neural Rendering FG", text);
        Assert.Contains("Dx12Upscaler=dlss", text);
    }

    [Fact]
    public void Framerate_aceita_auto_virgula_e_zero()
    {
        Assert.Equal("auto", OptiScalerConfig.NormalizeFramerateLimit(null));
        Assert.Equal("auto", OptiScalerConfig.NormalizeFramerateLimit(" AUTO "));
        Assert.Equal("0", OptiScalerConfig.NormalizeFramerateLimit("0"));
        Assert.Equal("59.5", OptiScalerConfig.NormalizeFramerateLimit("59,5"));
    }
}
