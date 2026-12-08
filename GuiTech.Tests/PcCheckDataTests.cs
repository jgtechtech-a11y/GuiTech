using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Quando a leitura do histórico falha, o sistema não pode ser tratado como medido.</summary>
public class PcCheckDataTests
{
    private static CrashReport Relatorio(string? erro) =>
        new(Array.Empty<CrashEvent>(), 0, 0, 0, 0, 0, erro);

    [Fact]
    public void Leitura_bem_sucedida_conta_como_dado_conhecido()
    {
        Assert.True(PcCheck.CrashDataKnown(Relatorio(null)));
    }

    [Fact]
    public void Leitura_com_erro_nao_conta_como_dado_conhecido()
    {
        Assert.False(PcCheck.CrashDataKnown(Relatorio("acesso negado ao log")));
    }

    [Fact]
    public void Sem_relatorio_nao_ha_dado()
    {
        Assert.False(PcCheck.CrashDataKnown(null));
    }
}
