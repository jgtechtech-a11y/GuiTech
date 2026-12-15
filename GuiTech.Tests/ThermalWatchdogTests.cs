using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// O watchdog nunca trata "sem leitura" como temperatura segura: depois do limite de leituras
/// ausentes seguidas, o chamador deve interromper o teste com motivo explícito.
/// </summary>
public sealed class ThermalWatchdogTests
{
    private const int Limit = 5;

    [Fact]
    public void Sensor_disponivel_nunca_interrompe()
    {
        var watchdog = new MissingTemperatureWatchdog(Limit, abortBeforeFirstReading: true);

        for (int i = 0; i < 20; i++)
            Assert.False(watchdog.Register(72f));

        Assert.Equal(0, watchdog.ConsecutiveMissing);
        Assert.True(watchdog.SeenValidReading);
    }

    [Fact]
    public void Sensor_indisponivel_desde_o_inicio_interrompe_no_limite()
    {
        var watchdog = new MissingTemperatureWatchdog(Limit, abortBeforeFirstReading: true);

        for (int i = 1; i < Limit; i++)
            Assert.False(watchdog.Register(null));
        Assert.True(watchdog.Register(null));
        Assert.Equal(Limit, watchdog.ConsecutiveMissing);
    }

    [Fact]
    public void Sensor_perdido_durante_o_teste_interrompe_apos_o_limite()
    {
        var watchdog = new MissingTemperatureWatchdog(Limit, abortBeforeFirstReading: true);
        Assert.False(watchdog.Register(80f));
        Assert.False(watchdog.Register(81f));

        for (int i = 1; i < Limit; i++)
            Assert.False(watchdog.Register(null));
        Assert.True(watchdog.Register(null));
    }

    [Fact]
    public void Sensor_recuperado_antes_do_limite_zera_a_contagem()
    {
        var watchdog = new MissingTemperatureWatchdog(Limit, abortBeforeFirstReading: true);
        Assert.False(watchdog.Register(80f));
        Assert.False(watchdog.Register(null));
        Assert.False(watchdog.Register(null));
        Assert.False(watchdog.Register(null));

        // Voltou a ler: a sequência anterior não pode somar com a próxima perda.
        Assert.False(watchdog.Register(75f));
        Assert.Equal(0, watchdog.ConsecutiveMissing);

        for (int i = 1; i < Limit; i++)
            Assert.False(watchdog.Register(null));
        Assert.True(watchdog.Register(null));
    }

    [Fact]
    public void Falha_persistente_continua_interrompendo()
    {
        var watchdog = new MissingTemperatureWatchdog(Limit, abortBeforeFirstReading: true);
        Assert.False(watchdog.Register(80f));

        bool abort = false;
        for (int i = 0; i < 12; i++)
            abort = watchdog.Register(null);

        Assert.True(abort);
        Assert.Equal(12, watchdog.ConsecutiveMissing);
    }

    [Fact]
    public void Sem_optin_so_arma_depois_da_primeira_leitura_valida()
    {
        // Modo do stress test: quem entrou sem sensor o fez por consentimento explícito na
        // tela; o watchdog não interrompe antes da primeira leitura válida.
        var watchdog = new MissingTemperatureWatchdog(Limit);

        for (int i = 0; i < Limit + 3; i++)
            Assert.False(watchdog.Register(null));

        Assert.False(watchdog.SeenValidReading);
        Assert.False(watchdog.Register(70f)); // arma a partir daqui
        for (int i = 1; i < Limit; i++)
            Assert.False(watchdog.Register(null));
        Assert.True(watchdog.Register(null));
    }

    [Fact]
    public void Zero_ou_negativo_conta_como_leitura_ausente()
    {
        var watchdog = new MissingTemperatureWatchdog(2, abortBeforeFirstReading: true);

        Assert.False(watchdog.Register(0f));
        Assert.True(watchdog.Register(-1f));
    }
}
