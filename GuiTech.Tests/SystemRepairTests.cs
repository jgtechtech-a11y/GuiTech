using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Regras puras da manutenção (montagem dos scripts). Nenhuma ferramenta é executada.</summary>
public class SystemRepairTests
{
    [Theory]
    [InlineData("C:", "C:")]
    [InlineData("C", "C:")]
    [InlineData(@"C:\", "C:")]
    [InlineData("c:", "C:")]
    [InlineData("d", "D:")]
    [InlineData("", "C:")]
    [InlineData(null, "C:")]
    public void Unidade_fica_com_uma_letra_e_um_dois_pontos(string? entrada, string esperado)
    {
        Assert.Equal(esperado, SystemRepair.NormalizeDrive(entrada));
    }

    [Theory]
    [InlineData("C:")]
    [InlineData("C")]
    [InlineData(@"C:\")]
    public void Script_do_chkdsk_nao_duplica_o_dois_pontos(string unidade)
    {
        foreach (bool reparar in new[] { false, true })
        {
            string script = SystemRepair.ScriptChkdsk(unidade, reparar);
            Assert.Contains("'C:'", script);
            Assert.DoesNotContain("C::", script);
        }
    }

    [Fact]
    public void Modo_reparo_usa_f_e_modo_verificacao_usa_scan()
    {
        Assert.EndsWith("/f", SystemRepair.ScriptChkdsk("C:", true));
        Assert.EndsWith("/scan", SystemRepair.ScriptChkdsk("C:", false));
    }
}
