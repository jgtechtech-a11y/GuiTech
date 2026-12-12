using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public class RamOptimizerProfileTests
{
    [Theory]
    [InlineData(4UL * RamProfiles.BytesPerGiB, RamProfileKind.Essential4)]
    [InlineData(RamProfiles.EssentialUpperLimitBytes, RamProfileKind.Essential4)]
    [InlineData(RamProfiles.EssentialUpperLimitBytes + 1UL, RamProfileKind.Balanced8)]
    [InlineData(8UL * RamProfiles.BytesPerGiB, RamProfileKind.Balanced8)]
    [InlineData(RamProfiles.BalancedUpperLimitBytes, RamProfileKind.Balanced8)]
    [InlineData(RamProfiles.BalancedUpperLimitBytes + 1UL, RamProfileKind.Performance16)]
    [InlineData(16UL * RamProfiles.BytesPerGiB, RamProfileKind.Performance16)]
    [InlineData(32UL * RamProfiles.BytesPerGiB, RamProfileKind.Performance16)]
    public void Recomendacao_respeita_capacidades_e_limites_em_bytes(ulong bytes, RamProfileKind esperado)
    {
        Assert.Equal(esperado, RamProfiles.Recommend(bytes));
    }

    [Theory]
    [InlineData(5UL * RamProfiles.BytesPerGiB, RamProfileKind.Essential4)]
    [InlineData(10UL * RamProfiles.BytesPerGiB, RamProfileKind.Balanced8)]
    [InlineData(24UL * RamProfiles.BytesPerGiB, RamProfileKind.Performance16)]
    public void Recomendacao_aceita_quantidades_intermediarias(ulong bytes, RamProfileKind esperado)
    {
        Assert.Equal(esperado, RamProfiles.Recommend(bytes));
    }

    [Fact]
    public void Ram_indisponivel_nao_gera_recomendacao()
    {
        Assert.False(RamProfiles.TryRecommend(null, out _));
        Assert.False(RamProfiles.TryRecommend(0, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => RamProfiles.Recommend(0));
    }

    [Fact]
    public void Selecao_manual_prevalece_sobre_a_recomendacao()
    {
        ulong quatroGiB = 4UL * RamProfiles.BytesPerGiB;
        Assert.Equal(RamProfileKind.Performance16, RamProfiles.SelectManually(RamProfileKind.Performance16, quatroGiB));
        Assert.Equal(RamProfileKind.Essential4, RamProfiles.SelectManually(RamProfileKind.Essential4, 32UL * RamProfiles.BytesPerGiB));
    }

    [Fact]
    public void Todos_os_perfis_proíbem_selecao_e_alteracao_automaticas()
    {
        Assert.Equal(3, RamProfiles.All.Count);
        Assert.All(RamProfiles.All, policy =>
        {
            Assert.False(policy.AutomaticallySelectStartupItems);
            Assert.False(policy.AllowsAutomaticStartupChanges);
        });
    }

    [Fact]
    public void Perfil_16_gb_prioriza_diagnostico_e_nao_recomenda_acao_agressiva()
    {
        var policy = RamProfiles.GetPolicy(RamProfileKind.Performance16);
        Assert.True(policy.DiagnosticsFirst);
        Assert.False(policy.BroadStartupReview);
        Assert.False(policy.PrioritizeMeasuredConsumption);
        Assert.False(policy.OfferBackgroundAppGuidance);
    }

    [Fact]
    public void Perfil_invalido_e_recusado()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RamProfiles.GetPolicy((RamProfileKind)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => RamProfiles.SelectManually((RamProfileKind)999));
    }
}
