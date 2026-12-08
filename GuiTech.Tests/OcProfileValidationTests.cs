using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Validação dos perfis de OC persistidos: campo ausente × valor inválido × válido, e a faixa da placa.
/// Nenhum ajuste é aplicado de verdade.
/// </summary>
public class OcProfileValidationTests
{
    private static OcProfile Valid() => new() { Name = "Jogo", Core = 1820, Mem = 1828, Power = 16 };

    [Fact]
    public void Perfil_valido_existente_continua_valido()
    {
        var v = OcProfileStore.Validate(Valid());
        Assert.True(v.Valid);
        Assert.Equal(OcProfileStore.OcProfileIssue.None, v.Issue);
    }

    [Fact]
    public void Perfil_inexistente_e_campo_ausente()
    {
        Assert.Equal(OcProfileStore.OcProfileIssue.MissingField, OcProfileStore.Validate(null).Issue);
    }

    [Fact]
    public void Nome_vazio_e_campo_ausente()
    {
        var p = Valid();
        p.Name = "  ";
        Assert.Equal(OcProfileStore.OcProfileIssue.MissingField, OcProfileStore.Validate(p).Issue);
    }

    [Theory]
    [InlineData(0, 1828)]
    [InlineData(1820, 0)]
    public void Clock_zero_do_json_incompleto_e_campo_ausente(int core, int mem)
    {
        var p = Valid();
        p.Core = core;
        p.Mem = mem;
        var v = OcProfileStore.Validate(p);
        Assert.Equal(OcProfileStore.OcProfileIssue.MissingField, v.Issue);
        Assert.Contains("não foi gravado", v.Reason);
    }

    [Fact]
    public void Clock_negativo_e_valor_invalido()
    {
        var p = Valid();
        p.Core = -500;
        Assert.Equal(OcProfileStore.OcProfileIssue.InvalidValue, OcProfileStore.Validate(p).Issue);
    }

    [Fact]
    public void Clock_absurdo_e_valor_invalido()
    {
        var p = Valid();
        p.Mem = 999_999_999;
        Assert.Equal(OcProfileStore.OcProfileIssue.InvalidValue, OcProfileStore.Validate(p).Issue);
    }

    [Theory]
    [InlineData(-150)]
    [InlineData(400)]
    public void Energia_fora_do_plausivel_e_valor_invalido(int power)
    {
        var p = Valid();
        p.Power = power;
        Assert.Equal(OcProfileStore.OcProfileIssue.InvalidValue, OcProfileStore.Validate(p).Issue);
    }

    [Fact]
    public void Energia_zero_e_negativa_do_fabricante_sao_validas()
    {
        var p = Valid();
        p.Power = 0;
        Assert.True(OcProfileStore.Validate(p).Valid);
        p.Power = -50;
        Assert.True(OcProfileStore.Validate(p).Valid);
    }

    [Fact]
    public void Perfil_dentro_da_faixa_da_placa_nao_tem_motivo_de_recusa()
    {
        Assert.Null(OcProfileStore.OutOfRangeReason(Valid(), 800, 1820, 1750, 1860, -50, 20));
    }

    [Fact]
    public void Perfil_fora_da_faixa_da_placa_explica_o_motivo()
    {
        string? motivo = OcProfileStore.OutOfRangeReason(Valid(), 800, 1800, 1750, 1860, -50, 20);
        Assert.NotNull(motivo);
        Assert.Contains("1820", motivo);
        Assert.Contains("800–1800", motivo);
    }

    [Fact]
    public void Energia_fora_da_faixa_da_placa_tambem_e_recusada()
    {
        Assert.NotNull(OcProfileStore.OutOfRangeReason(Valid(), 800, 1820, 1750, 1860, -20, 10));
    }
}
