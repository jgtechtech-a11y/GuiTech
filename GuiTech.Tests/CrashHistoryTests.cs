using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Leitura de travamentos: tradução do BugCheck e montagem do resumo (sem depender do log da máquina).</summary>
public class CrashHistoryTests
{
    [Theory]
    [InlineData(0x116u, "VIDEO_TDR_FAILURE")]
    [InlineData(0x124u, "WHEA_UNCORRECTABLE_ERROR")]
    [InlineData(0x1Eu, "KMODE_EXCEPTION_NOT_HANDLED")]
    [InlineData(0x50u, "PAGE_FAULT_IN_NONPAGED_AREA")]
    [InlineData(0xD1u, "DRIVER_IRQL_NOT_LESS_OR_EQUAL")]
    public void Codigos_conhecidos_tem_nome(uint codigo, string nome) =>
        Assert.Equal(nome, CrashHistory.BugCheckName(codigo));

    [Fact]
    public void Codigo_desconhecido_nao_quebra() =>
        Assert.Equal("código desconhecido", CrashHistory.BugCheckName(0xDEAD));

    [Theory]
    [InlineData("O computador foi reiniciado após uma verificação de erros. Código: 0x00000124 (0x0)", 0x124u)]
    [InlineData("Bugcheck 0x00000116", 0x116u)]
    [InlineData("0xDEADBEEF", 0xDEADBEEFu)]
    public void Extrai_o_codigo_do_texto_do_evento(string texto, uint esperado) =>
        Assert.Equal(esperado, CrashHistory.BugCheckCode(texto));

    [Theory]
    [InlineData("")]
    [InlineData("sem código")]
    [InlineData(null)]
    public void Texto_sem_codigo_devolve_nulo(string? texto) =>
        Assert.Null(CrashHistory.BugCheckCode(texto));

    [Fact]
    public void Todo_codigo_tem_uma_orientacao()
    {
        Assert.False(string.IsNullOrWhiteSpace(CrashHistory.BugCheckAdvice(0x124)));
        Assert.False(string.IsNullOrWhiteSpace(CrashHistory.BugCheckAdvice(0x116)));
        Assert.False(string.IsNullOrWhiteSpace(CrashHistory.BugCheckAdvice(null)));
    }

    [Fact]
    public void Resumo_conta_os_tipos_de_travamento()
    {
        var report = new CrashReport(new[]
        {
            new CrashEvent(DateTime.Now, CrashKind.BlueScreen, 1001, "WER", "Código 0x124", "x"),
            new CrashEvent(DateTime.Now.AddHours(-1), CrashKind.Shutdown, 41, "Kernel-Power", "queda", "y"),
        }, BlueScreens: 1, Shutdowns: 1, DiskErrors: 0, Whea: 0, GpuResets: 0, Error: null);

        Assert.Contains("1 tela(s) azul", report.Summary);
        Assert.Contains("1 desligamento(s)", report.Summary);
        Assert.True(report.Any);
        Assert.Equal("Tela azul", report.Last!.KindText);
    }

    [Fact]
    public void Sem_eventos_o_resumo_e_tranquilizador()
    {
        var report = new CrashReport(Array.Empty<CrashEvent>(), 0, 0, 0, 0, 0, null);
        Assert.False(report.Any);
        Assert.Contains("Nenhuma", report.Summary);
    }

    [Fact]
    public void Reinicio_do_driver_de_video_entra_no_resumo()
    {
        var report = new CrashReport(new[]
        {
            new CrashEvent(DateTime.Now, CrashKind.Driver, 4101, "Display", "TDR", "x"),
        }, 0, 0, 0, 0, 2, null);

        Assert.Contains("2 reinício(s) do driver", report.Summary);
        Assert.Equal("Driver de vídeo", report.Last!.KindText);
    }
}
