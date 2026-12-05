using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public class AppearanceTests
{
    [Fact]
    public void Intensidade_maxima_deixa_a_imagem_mais_aparente()
    {
        double forte = AppearanceRules.DimFromStrength(100);
        double fraca = AppearanceRules.DimFromStrength(0);

        Assert.Equal(AppearanceRules.MinDim, forte);
        Assert.Equal(AppearanceRules.MaxDim, fraca);
        Assert.True(forte < fraca); // véu menor = imagem mais visível
    }

    [Fact]
    public void Intensidade_invalida_cai_no_padrao()
    {
        Assert.Equal(AppearanceRules.DimFromStrength(45), AppearanceRules.DimFromStrength(double.NaN));
        Assert.Equal(AppearanceRules.DimFromStrength(0), AppearanceRules.DimFromStrength(-50));
        Assert.Equal(AppearanceRules.DimFromStrength(100), AppearanceRules.DimFromStrength(500));
    }

    [Fact]
    public void Tema_claro_fecha_o_veu_um_pouco()
    {
        double escuro = AppearanceRules.ScrimOpacity(45, light: false);
        double claro = AppearanceRules.ScrimOpacity(45, light: true);

        Assert.True(claro > escuro);
        Assert.InRange(escuro, AppearanceRules.MinDim, 0.97);
        Assert.InRange(claro, AppearanceRules.MinDim, 0.97);
    }

    [Fact]
    public void Veu_nunca_fica_totalmente_opaco()
    {
        // Nem no mínimo de intensidade o véu pode virar 100% (senão a imagem some).
        Assert.True(AppearanceRules.ScrimOpacity(0, light: true) < 1.0);
    }
}
