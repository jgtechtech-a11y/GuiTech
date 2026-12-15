using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Plano de energia com runner falso: nenhum teste toca o plano real. O comportamento pinado é
/// o do ALTO-5 — restauração só é sucesso quando o GUID ativo foi comprovado; qualquer falha
/// (exit code, timeout, "sucesso" mentiroso) lança e preserva o backup.
/// </summary>
public sealed class WindowsTweaksPowerTests : IDisposable
{
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    private readonly FakePowerCfg _fake = new();
    private readonly WindowsTweaks.IPowerCfgRunner _previous;

    public WindowsTweaksPowerTests()
    {
        _previous = WindowsTweaks.PowerCfgRunnerImpl;
        WindowsTweaks.PowerCfgRunnerImpl = _fake;
    }

    public void Dispose() => WindowsTweaks.PowerCfgRunnerImpl = _previous;

    private static Tweak PowerTweak() => WindowsTweaks.All().First(t => t.Id == "power");

    [Fact]
    public void Aplicar_alto_desempenho_ativa_e_guarda_o_plano_anterior()
    {
        _fake.Active = Balanced;
        var settings = new AppSettings();

        PowerTweak().Write(true, settings);

        Assert.Equal(HighPerformance, _fake.Active);
        Assert.Equal(Balanced, settings.TweakBackup["power"]);
    }

    [Fact]
    public void Restaurar_ativa_o_plano_original_comprovado()
    {
        _fake.Active = HighPerformance;
        var settings = new AppSettings();
        settings.TweakBackup["power"] = Balanced;

        PowerTweak().Restore(settings);

        Assert.Equal(Balanced, _fake.Active);
    }

    [Fact]
    public void Restaurar_quando_ja_esta_no_plano_original_nao_chama_setactive()
    {
        _fake.Active = Balanced;
        var settings = new AppSettings();
        settings.TweakBackup["power"] = Balanced;

        PowerTweak().Restore(settings);

        Assert.Equal(0, _fake.SetActiveCalls);
    }

    [Fact]
    public void Falha_do_powercfg_na_restauracao_lanca_e_preserva_o_backup()
    {
        _fake.Active = HighPerformance;
        _fake.FailSetActive = true;
        var settings = new AppSettings();
        settings.TweakBackup["power"] = Balanced;

        // RestoreAll só limpa o backup quando ninguém lança — a exceção é o que o preserva.
        Assert.Throws<InvalidOperationException>(() => PowerTweak().Restore(settings));
        Assert.Equal(HighPerformance, _fake.Active);
        Assert.True(settings.TweakBackup.ContainsKey("power"));
    }

    [Fact]
    public void Timeout_do_powercfg_lanca_e_preserva_o_backup()
    {
        _fake.Active = HighPerformance;
        _fake.Timeout = true;
        var settings = new AppSettings();
        settings.TweakBackup["power"] = Balanced;

        Assert.Throws<InvalidOperationException>(() => PowerTweak().Restore(settings));
        Assert.True(settings.TweakBackup.ContainsKey("power"));
    }

    [Fact]
    public void Sucesso_mentiroso_do_setactive_e_detectado_pela_releitura()
    {
        _fake.Active = HighPerformance;
        _fake.LieOnSetActive = true; // exit 0, mas o plano ativo não muda
        var settings = new AppSettings();
        settings.TweakBackup["power"] = Balanced;

        Assert.Throws<InvalidOperationException>(() => PowerTweak().Restore(settings));
        Assert.True(settings.TweakBackup.ContainsKey("power"));
    }

    [Fact]
    public void Falha_ao_aplicar_tambem_lanca()
    {
        _fake.Active = Balanced;
        _fake.FailSetActive = true;
        var settings = new AppSettings();

        Assert.Throws<InvalidOperationException>(() => PowerTweak().Write(true, settings));
        Assert.Equal(Balanced, _fake.Active);
        // O original foi capturado antes da escrita (para a próxima tentativa), sem sucesso falso.
        Assert.Equal(Balanced, settings.TweakBackup["power"]);
    }

    private sealed class FakePowerCfg : WindowsTweaks.IPowerCfgRunner
    {
        public string Active = Balanced;
        public bool FailSetActive;
        public bool Timeout;
        public bool LieOnSetActive;
        public int SetActiveCalls;

        public (int ExitCode, string Output, bool TimedOut) Run(string args)
        {
            if (args.Contains("/setactive", StringComparison.OrdinalIgnoreCase))
            {
                SetActiveCalls++;
                if (Timeout) return (-1, "", true);
                if (FailSetActive) return (1, "Acesso negado.", false);
                if (!LieOnSetActive)
                    Active = args.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1].Trim();
                return (0, "", false);
            }
            if (args.Contains("/getactivescheme", StringComparison.OrdinalIgnoreCase))
                return (0, $"GUID do esquema de energia atual: {Active}", false);
            if (args.Contains("/list", StringComparison.OrdinalIgnoreCase))
                return (0, $"GUID do esquema de energia: {HighPerformance} (Alto desempenho)", false);
            return (0, "", false);
        }
    }
}
