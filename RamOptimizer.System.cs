namespace GuiTech;

/// <summary>Relógio injetável para diários, concorrência e testes determinísticos.</summary>
public interface IRamClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemRamClock : IRamClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>Fonte de métricas; valores que falharem chegam como null, não como zero.</summary>
public interface IRamMemorySource
{
    RamMetricsSnapshot Read();
}

public interface IRamProcessInventory
{
    IReadOnlyList<RamProcessMemoryInfo> ReadTop(int maximumCount);
}

public interface IRamPlatform
{
    RamPlatformInfo Current { get; }
}

public interface IRamStartupInventory
{
    IReadOnlyList<RamStartupItem> List();
}

/// <summary>
/// Acesso transacional ao Registro. Implementações devem distinguir valor ausente de falha de leitura:
/// falhas são exceções; snapshots ausentes só representam ausência comprovada.
/// </summary>
public interface IRamRegistry
{
    IReadOnlyList<RamRegistryValueInfo> ReadValues(RamRegistryHiveKind hive, RamRegistryViewKind view, string keyPath);
    RamRegistrySnapshot Read(RamRegistryLocation location);
    void WriteBinary(RamRegistryLocation location, byte[] data);
    void DeleteValue(RamRegistryLocation location);
    void DeleteKeyIfEmpty(RamRegistryLocation location);
}

/// <summary>Persistência isolada do RAM Optimizer. Não escreve no Registro nem cria tarefas.</summary>
public interface IRamStateStore
{
    RamStateLoadResult Load();
    void Save(RamOptimizerState state);
}
