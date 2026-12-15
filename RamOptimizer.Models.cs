namespace GuiTech;

/// <summary>Perfis de recomendação do RAM Optimizer. Nenhum perfil executa limpeza automática.</summary>
public enum RamProfileKind
{
    Essential4 = 4,
    Balanced8 = 8,
    Performance16 = 16,
}

public enum RamOptimizerStatus
{
    NotApplied,
    Applied,
    Partial,
    Error,
    RestartPending,
    Restored,
}

public enum RamOperationKind
{
    ApplyProfile,
    Restore,
    Rollback,
    VerifyAfterBoot,
}

public enum RamOperationStatus
{
    InProgress,
    Succeeded,
    Partial,
    Failed,
    Restored,
    Uncertain,
}

public enum RamChangeStatus
{
    Planned,
    Applying,
    Applied,
    Restored,
    ExternalConflict,
    Failed,
    RolledBack,
    RollbackFailed,
    Uncertain,
}

public enum RamStartupSourceKind
{
    CurrentUserRun,
    CurrentUserRunOnce,
    CurrentUserStartupFolder,
    MachineRun,
    MachineRun32,
    MachineRunOnce,
    MachineRunOnce32,
    CommonStartupFolder,
}

public enum RamStartupEnableState
{
    Enabled,
    Disabled,
    Unknown,
}

public enum RamStartupItemStatus
{
    Manageable,
    ReadOnly,
    AlreadyDisabled,
    Unknown,
    InvalidData,
    AccessDenied,
    Ambiguous,
    ExternalConflict,
}

public enum RamRegistryHiveKind
{
    CurrentUser,
    LocalMachine,
}

public enum RamRegistryViewKind
{
    Default,
    Registry32,
    Registry64,
}

/// <summary>Local exato de um valor. Não contém dados e pode ser persistido com segurança.</summary>
public sealed class RamRegistryLocation
{
    public RamRegistryHiveKind Hive { get; set; }
    public RamRegistryViewKind View { get; set; }
    public string KeyPath { get; set; } = "";
    public string ValueName { get; set; } = "";
}

/// <summary>Valor encontrado durante a enumeração de uma chave Run/RunOnce.</summary>
public sealed class RamRegistryValueInfo
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? StringValue { get; set; }
}

/// <summary>Identidade de localização da entrada; o conteúdo do programa fica em SourceFingerprint.</summary>
public sealed class RamStartupIdentity
{
    public string Id { get; set; } = "";
    public RamStartupSourceKind SourceKind { get; set; }
    public RamRegistryLocation? Source { get; set; }
    public RamRegistryLocation Approval { get; set; } = new();
    public string? StartupFilePath { get; set; }
    public string SourceFingerprint { get; set; } = "";
}

/// <summary>Snapshot integral: ausência de chave/valor é diferente de um valor vazio.</summary>
public sealed class RamRegistrySnapshot
{
    public bool KeyExisted { get; set; }
    public bool ValueExisted { get; set; }
    public string? Kind { get; set; }
    public string? DataBase64 { get; set; }
}

/// <summary>Entrada apresentada na interface. Itens inelegíveis continuam disponíveis para consulta.</summary>
public sealed class RamStartupItem
{
    public RamStartupIdentity Identity { get; set; } = new();
    public string DisplayName { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Command { get; set; } = "";
    public RamStartupEnableState EnableState { get; set; } = RamStartupEnableState.Unknown;
    public RamStartupItemStatus Status { get; set; } = RamStartupItemStatus.Unknown;
    public bool Eligible { get; set; }
    public string? IneligibilityReason { get; set; }
    public RamRegistrySnapshot? ApprovalSnapshot { get; set; }
    public ulong? WorkingSetBytes { get; set; }
}

/// <summary>Alteração e seus dois lados: original e valor que deve permanecer após a aplicação.</summary>
public sealed class RamStartupChange
{
    public string Id { get; set; } = "";
    public string OperationId { get; set; } = "";
    public RamProfileKind Profile { get; set; }
    public RamStartupIdentity Identity { get; set; } = new();
    public RamRegistrySnapshot Original { get; set; } = new();
    public RamRegistrySnapshot Applied { get; set; } = new();
    public RamChangeStatus Status { get; set; } = RamChangeStatus.Planned;
    public DateTimeOffset? AppliedAtUtc { get; set; }
    public DateTimeOffset? VerifiedAtUtc { get; set; }
    public string? Error { get; set; }
}

public sealed class RamProcessMemoryInfo
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = "";
    public string? ExecutablePath { get; set; }
    public ulong? WorkingSetBytes { get; set; }
}

/// <summary>Amostra pontual. Campos ausentes são indisponíveis, nunca zero presumido.</summary>
public sealed class RamMetricsSnapshot
{
    public DateTimeOffset CapturedAtUtc { get; set; }
    public string? BootId { get; set; }
    public string? InstalledSource { get; set; }
    public ulong? InstalledBytes { get; set; }
    public ulong? UsableBytes { get; set; }
    public ulong? AvailableBytes { get; set; }
    public ulong? InUseBytes { get; set; }
    public double? UtilizationPercent { get; set; }
    public ulong? CommittedBytes { get; set; }
    public ulong? CommitLimitBytes { get; set; }
    public uint? ProcessCount { get; set; }
    public int? EnabledStartupCount { get; set; }
    public double? IdleCpuPercent { get; set; }
    public List<RamProcessMemoryInfo> Processes { get; set; } = new();
}

public sealed class RamOperationRecord
{
    public string OperationId { get; set; } = "";
    public RamOperationKind Kind { get; set; }
    public RamOperationStatus Status { get; set; } = RamOperationStatus.InProgress;
    public RamProfileKind? Profile { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string? Error { get; set; }
    public RamMetricsSnapshot? Before { get; set; }
    public RamMetricsSnapshot? ImmediateAfter { get; set; }
    public RamMetricsSnapshot? AfterReboot { get; set; }
    public List<RamStartupChange> Items { get; set; } = new();
}

public sealed class RamProfilePreference
{
    public RamProfileKind Profile { get; set; }
    public List<string> StartupIds { get; set; } = new();
}

/// <summary>Único objeto persistido pelo recurso. Não mistura o estado com as demais configurações do GuiTech.</summary>
public sealed class RamOptimizerState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public RamProfileKind? SelectedProfile { get; set; }
    public RamProfileKind? AppliedProfile { get; set; }
    public RamOptimizerStatus Status { get; set; } = RamOptimizerStatus.NotApplied;
    public string? BootId { get; set; }
    public bool RestartPending { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string? LastError { get; set; }
    public List<RamProfilePreference> Preferences { get; set; } = new();
    public List<RamStartupChange> Changes { get; set; } = new();
    public RamOperationRecord? ActiveOperation { get; set; }
    public List<RamOperationRecord> History { get; set; } = new();

    public static RamOptimizerState CreateNew(DateTimeOffset now) => new() { UpdatedAtUtc = now };
}

public enum RamStateLoadStatus
{
    New,
    Loaded,
    Recovered,
    Corrupt,
    /// <summary>O arquivo existe mas não pôde ser lido agora (em uso/negado): não é corrupção.</summary>
    Unavailable,
}

public sealed record RamStateLoadResult(
    RamStateLoadStatus Status,
    RamOptimizerState? State,
    IReadOnlyList<string> Messages)
{
    public bool Usable => State != null;
}

public sealed record RamPlatformInfo(
    Version OsVersion,
    bool IsElevated,
    string BootId);
