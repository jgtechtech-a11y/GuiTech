using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Limitador do overlay: a regra é a mesma para NVIDIA e AMD; só o texto oficial muda.</summary>
public class BottleneckTests
{
    [Theory]
    [InlineData(Limiter.Gpu, "GPU")]
    [InlineData(Limiter.Cpu, "CPU")]
    [InlineData(Limiter.Vram, "VRAM")]
    [InlineData(Limiter.Ram, "RAM")]
    [InlineData(Limiter.Thermal, "temperatura")]
    [InlineData(Limiter.Capped, "nada")]
    public void Nome_curto_cabe_no_overlay(Limiter limiter, string esperado) =>
        Assert.Equal(esperado, BottleneckAnalyzer.Short(limiter));

    private static LoadSample Sample(
        float? gpu = 10, float? cpu = 10, float? maxCore = 10, double? vram = 20, float? ram = 20,
        bool thermal = false) =>
        new(gpu, cpu, maxCore, "núcleo 1", vram, ram, 60, 60, thermal, 60);

    [Fact]
    public void Vram_cheia_tem_prioridade() =>
        Assert.Equal(Limiter.Vram, Sample(gpu: 99, vram: 98).Classify());

    [Fact]
    public void Termico_vem_antes_de_gpu_no_limite() =>
        Assert.Equal(Limiter.Thermal, Sample(gpu: 99, thermal: true).Classify());

    [Fact]
    public void Gpu_em_90_por_cento_ou_mais_e_o_limite() =>
        Assert.Equal(Limiter.Gpu, Sample(gpu: 92).Classify());

    [Fact]
    public void Cpu_so_limita_quando_a_gpu_esta_sobrando() =>
        Assert.Equal(Limiter.Cpu, Sample(gpu: 50, maxCore: 90).Classify());

    [Fact]
    public void Ram_cheia_com_cpu_e_gpu_folgado() =>
        Assert.Equal(Limiter.Ram, Sample(gpu: 10, cpu: 10, maxCore: 10, ram: 95).Classify());

    [Fact]
    public void Sem_nada_no_limite_sobra_trava_ou_vsync() =>
        Assert.Equal(Limiter.Capped, Sample().Classify());
}
