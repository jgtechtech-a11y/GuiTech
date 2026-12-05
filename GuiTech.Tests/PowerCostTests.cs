using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Custo de luz: conta simples e leitura tolerante do que o usuário digita.</summary>
public class PowerCostTests
{
    [Fact]
    public void Consumo_mensal_usa_a_formula_de_kwh()
    {
        // 200 W por 4 h/dia, 30 dias = 24 kWh
        Assert.Equal(24, PowerCost.MonthlyKwh(200, 4), 3);
    }

    [Fact]
    public void Custo_em_reais_multiplica_pela_tarifa()
    {
        Assert.Equal(24, PowerCost.MonthlyReais(200, 4, 1.00), 3);
        Assert.Equal(22.8, PowerCost.MonthlyReais(200, 4, 0.95), 3);
    }

    [Theory]
    [InlineData(0, 4, 0)]
    [InlineData(-10, 4, 0)]
    [InlineData(200, 0, 0)]
    public void Sem_consumo_ou_sem_horas_da_zero(double watts, double horas, double esperado) =>
        Assert.Equal(esperado, PowerCost.MonthlyKwh(watts, horas), 3);

    [Fact]
    public void Tarifa_invalida_nao_gera_custo()
    {
        Assert.Equal(0, PowerCost.MonthlyReais(200, 4, 0), 3);
    }

    [Theory]
    [InlineData("4", 4.0)]
    [InlineData("4,5", 4.5)]
    [InlineData("4.5", 4.5)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData(" 6 ", 6.0)]
    public void Aceita_virgula_e_ponto(string texto, double esperado) =>
        Assert.Equal(esperado, PowerCost.ParseDouble(texto, 1), 3);

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    public void Texto_invalido_usa_o_padrao(string texto) =>
        Assert.Equal(7, PowerCost.ParseDouble(texto, 7), 3);

    [Fact]
    public void Horas_e_tarifa_ficam_dentro_de_limites()
    {
        Assert.Equal(24, PowerCost.ClampHours(100));
        Assert.Equal(0.1, PowerCost.ClampHours(0));
        Assert.Equal(100, PowerCost.ClampTariff(999));
        Assert.Equal(0.01, PowerCost.ClampTariff(-5));
    }

    [Fact]
    public void Formata_em_reais_com_duas_casas() =>
        Assert.Contains("R$", PowerCost.FormatReais(12.345));
}
