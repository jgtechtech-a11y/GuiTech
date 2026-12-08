using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Nota do PC: as faixas precisam ser previsíveis e a média não pode "esconder" uma peça ruim.</summary>
public class PcScoreTests
{
    [Theory]
    [InlineData(0.30, 100)]
    [InlineData(0.50, 100)]
    [InlineData(0.70, 78)]   // 100 - (0,20/0,40)*45 = 77,5 → 78
    [InlineData(0.90, 55)]
    [InlineData(1.00, 20)]
    public void Memoria_segue_as_faixas(double usado, int esperado) =>
        Assert.Equal(esperado, PcScore.FromMemory(usado));

    [Fact]
    public void Memoria_quanto_mais_cheia_menor_a_nota()
    {
        int anterior = int.MaxValue;
        for (double usado = 0; usado <= 1.0; usado += 0.05)
        {
            int nota = PcScore.FromMemory(usado);
            Assert.True(nota <= anterior, $"A nota subiu em {usado:P0}");
            anterior = nota;
        }
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(2L * 1024 * 1024 * 1024, 90)]
    [InlineData(5L * 1024 * 1024 * 1024, 78)]
    [InlineData(60L * 1024 * 1024 * 1024, 15)]
    public void Cache_tem_nota_de_100_a_15(long bytes, int esperado) =>
        Assert.Equal(esperado, PcScore.FromCache(bytes));

    [Theory]
    [InlineData(0.50, 100)]
    [InlineData(0.25, 100)]
    [InlineData(0.10, 70)]
    [InlineData(0.05, 45)]
    [InlineData(0.00, 10)]
    public void Espaco_livre_segue_as_faixas(double livre, int esperado) =>
        Assert.Equal(esperado, PcScore.FromDiskFree(livre));

    [Fact]
    public void Disco_sem_espaco_nunca_fica_abaixo_de_10() =>
        Assert.Equal(10, PcScore.FromDiskFree(0));

    [Fact]
    public void Disco_com_alerta_derruba_a_nota()
    {
        Assert.Equal(100, PcScore.FromDiskHealth(0));
        Assert.Equal(40, PcScore.FromDiskHealth(1));
        Assert.Equal(20, PcScore.FromDiskHealth(3));
    }

    [Theory]
    [InlineData(60f, 100)]
    [InlineData(70f, 100)]
    [InlineData(80f, 85)]
    [InlineData(90f, 60)]
    [InlineData(100f, 25)]
    public void Temperatura_da_cpu_segue_as_faixas(float temp, int esperado) =>
        Assert.Equal(esperado, PcScore.FromCpuTemp(temp));

    [Fact]
    public void Sem_leitura_de_temperatura_nao_perde_ponto()
    {
        Assert.Equal(100, PcScore.FromCpuTemp(null));
        Assert.Equal(100, PcScore.FromGpuTemp(null));
    }

    [Fact]
    public void Avaliacao_monta_uma_parte_por_area_lida()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput
        {
            MemoryUsed = 0.4,
            CacheBytes = 0,
            SystemFreeRatio = 0.5,
            DiskHealthKnown = true,
            DiskAlerts = 0,
            CpuTemp = 55,
            GpuTemp = 60,
            SystemDataKnown = true,
        });

        Assert.Equal(new[] { "Memória", "Armazenamento", "Temperatura", "Sistema" },
                     resultado.Parts.Select(p => p.Name).ToArray());
        Assert.Equal(100, resultado.Overall);
        Assert.Equal("Excelente", resultado.Verdict);
        Assert.Equal("Memória", resultado.Weakest!.Name);
    }

    [Fact]
    public void Peca_ruim_puxa_a_media_para_baixo()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput
        {
            MemoryUsed = 0.3,            // 100
            CacheBytes = 0,
            SystemFreeRatio = 0.5,       // 100
            DiskHealthKnown = true,
            DiskAlerts = 2,              // 20 → armazenamento 20
            CpuTemp = 50,                // 100
            GpuTemp = 55,                // 100
        });

        Assert.True(resultado.Overall < 90, $"Média ficou alta demais: {resultado.Overall}");
        Assert.Equal("Armazenamento", resultado.Weakest!.Name);
        Assert.Equal(20, resultado.Weakest.Score);
    }

    [Fact]
    public void Sem_temperatura_a_area_nao_entra()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput { MemoryUsed = 0.5 });
        Assert.DoesNotContain(resultado.Parts, p => p.Name == "Temperatura");
        // Sem leitura de sistema, a área também não entra (não é "saudável por ausência de dados").
        Assert.DoesNotContain(resultado.Parts, p => p.Name == "Sistema");
    }

    [Fact]
    public void Sem_nenhum_dado_a_avaliacao_e_inconclusiva()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput());

        Assert.False(resultado.HasEnoughData);
        Assert.Equal(0, resultado.MeasuredGroups);
        Assert.Empty(resultado.Parts);
        Assert.Equal("Avaliação inconclusiva", resultado.Verdict);
        Assert.DoesNotContain("Excelente", resultado.Headline);
    }

    [Fact]
    public void So_memoria_medida_nao_gera_nota_excelente()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput { MemoryUsed = 0.4 });

        Assert.False(resultado.HasEnoughData);
        Assert.Equal(1, resultado.MeasuredGroups);
        Assert.NotEqual("Excelente", resultado.Verdict);
        Assert.Contains("inconclusiva", resultado.CoverageText);
    }

    [Fact]
    public void Cobertura_suficiente_preserva_a_logica_de_nota()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput
        {
            MemoryUsed = 0.4,
            CacheBytes = 0,
            SystemFreeRatio = 0.5,
            DiskHealthKnown = true,
            CpuTemp = 55,
            GpuTemp = 60,
            SystemDataKnown = true,
        });

        Assert.True(resultado.HasEnoughData);
        Assert.Equal(4, resultado.MeasuredGroups);
        Assert.Equal(100, resultado.Overall);
        Assert.Equal("Excelente", resultado.Verdict);
    }

    [Fact]
    public void Sistema_medido_entra_mesmo_sem_outras_leituras()
    {
        var resultado = PcScore.Evaluate(new PcScoreInput { SystemDataKnown = true, ProblemDevices = 1 });

        Assert.Contains(resultado.Parts, p => p.Name == "Sistema");
        Assert.False(resultado.HasEnoughData); // só 1 área medida continua inconclusivo
    }

    [Theory]
    [InlineData(95, "Excelente")]
    [InlineData(90, "Excelente")]
    [InlineData(89, "Bom")]
    [InlineData(78, "Bom")]
    [InlineData(77, "Dá para melhorar")]
    [InlineData(62, "Dá para melhorar")]
    [InlineData(61, "Precisa de atenção")]
    [InlineData(45, "Precisa de atenção")]
    [InlineData(44, "Crítico")]
    public void Veredito_bate_com_a_nota(int nota, string esperado) =>
        Assert.Equal(esperado, PcScore.VerdictFor(nota));
}
