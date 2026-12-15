namespace GuiTech;

/// <summary>
/// Contagem de leituras de temperatura ausentes durante um teste com carga. A ideia é nunca
/// tratar "sem leitura" como "temperatura segura": depois de N leituras seguidas sem valor,
/// o teste deve parar com motivo explícito em vez de seguir aquecendo sem corte térmico.
/// </summary>
internal sealed class MissingTemperatureWatchdog
{
    private readonly int _maxConsecutiveMissing;
    private readonly bool _abortBeforeFirstReading;

    /// <param name="maxConsecutiveMissing">Quantas leituras ausentes seguidas disparam a interrupção.</param>
    /// <param name="abortBeforeFirstReading">
    /// true: aborta mesmo se o sensor nunca respondeu (verificação de OC, sem opt-in).
    /// false: só arma depois da primeira leitura válida — quem entrou no stress sem sensor o fez
    /// por consentimento explícito na tela (diálogo), e não é interrompido por uma escolha já avisada.
    /// </param>
    public MissingTemperatureWatchdog(int maxConsecutiveMissing, bool abortBeforeFirstReading = false)
    {
        _maxConsecutiveMissing = Math.Max(1, maxConsecutiveMissing);
        _abortBeforeFirstReading = abortBeforeFirstReading;
    }

    public int ConsecutiveMissing { get; private set; }
    public bool SeenValidReading { get; private set; }

    /// <summary>Registra uma leitura (null = sensor não respondeu). true quando é hora de interromper.</summary>
    public bool Register(float? temperature)
    {
        if (temperature is > 0)
        {
            SeenValidReading = true;
            ConsecutiveMissing = 0;
            return false;
        }

        ConsecutiveMissing++;
        bool armed = SeenValidReading || _abortBeforeFirstReading;
        return armed && ConsecutiveMissing >= _maxConsecutiveMissing;
    }
}
