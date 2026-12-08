using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Conferência dos valores lidos na placa (mesma regra usada na aplicação e no rollback).
/// Nenhuma chamada ao driver é feita: os arrays são dados controlados.
/// </summary>
public class GpuFanTests
{
    [Fact]
    public void Leitura_igual_aos_valores_esperados_confirma()
    {
        var atual = new int[] { 50, 40, 60, 50 };
        var esperado = new Dictionary<int, int> { [0] = 50, [1] = 40, [3] = 50 };

        Assert.True(AmdGpuFan.ValuesMatch(atual, esperado));
    }

    [Fact]
    public void Tolerancia_de_um_ponto_continua_valendo()
    {
        var atual = new int[] { 51, 39 };
        var esperado = new Dictionary<int, int> { [0] = 50, [1] = 40 };

        Assert.True(AmdGpuFan.ValuesMatch(atual, esperado));
    }

    [Fact]
    public void Divergencia_nao_confirma_aplicacao_nem_rollback()
    {
        var atual = new int[] { 50, 90 };
        var esperado = new Dictionary<int, int> { [1] = 40 };

        Assert.False(AmdGpuFan.ValuesMatch(atual, esperado));
    }

    [Fact]
    public void Leitura_falha_nao_confirma_nada()
    {
        Assert.False(AmdGpuFan.ValuesMatch(null, new Dictionary<int, int> { [0] = 50 }));
    }

    [Fact]
    public void Indice_fora_da_leitura_nao_confirma()
    {
        Assert.False(AmdGpuFan.ValuesMatch(new[] { 50 }, new Dictionary<int, int> { [5] = 50 }));
    }
}
