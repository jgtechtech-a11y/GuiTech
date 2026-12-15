using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuiTech;

/// <summary>
/// Estado versionado e verificável do RAM Optimizer. Load é sempre somente leitura;
/// Save usa um arquivo temporário no mesmo volume e substituição atômica.
/// </summary>
public sealed class RamJsonStateStore : IRamStateStore
{
    public const int CurrentFormatVersion = 1;
    private const long MaximumStateBytes = 8 * 1024 * 1024;
    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions CompactJson = CreateOptions(writeIndented: false);
    private static readonly JsonSerializerOptions IndentedJson = CreateOptions(writeIndented: true);

    private readonly string _filePath;
    private readonly string _backupPath;
    private readonly IRamClock _clock;
    private bool _blockSavesAfterCorruption;

    public RamJsonStateStore(string filePath, IRamClock? clock = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Caminho do estado não informado.", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
        GuiTechTestIsolation.EnsureWritablePath(_filePath);
        _backupPath = _filePath + ".bak";
        _clock = clock ?? new SystemRamClock();
    }

    public static string DefaultFilePath => Path.Combine(AppSettings.Folder, "ram-optimizer-state.json");
    public string FilePath => _filePath;
    public string BackupFilePath => _backupPath;

    public RamStateLoadResult Load()
    {
        lock (Gate)
        {
            _blockSavesAfterCorruption = false;
            var messages = new List<string>();
            bool transient = false;
            bool mainExists = File.Exists(_filePath);
            bool backupExists = File.Exists(_backupPath);

            if (mainExists)
            {
                if (TryRead(_filePath, out var state, out string? error, out bool soft))
                    return new(RamStateLoadStatus.Loaded, state, messages);
                transient |= soft;
                messages.Add((soft ? "Estado principal ilegível agora: " : "Estado principal inválido: ") + error);
            }

            if (backupExists)
            {
                if (TryRead(_backupPath, out var recovered, out string? backupError, out bool backupSoft))
                {
                    messages.Add("O estado foi recuperado da cópia de segurança; os arquivos existentes não foram alterados pela leitura.");
                    return new(RamStateLoadStatus.Recovered, recovered, messages);
                }
                transient |= backupSoft;
                messages.Add((backupSoft ? "Cópia de segurança ilegível agora: " : "Cópia de segurança inválida: ") + backupError);
            }

            if (mainExists || backupExists)
            {
                if (transient)
                {
                    // Nada é apagado nem bloqueado no disco: o arquivo pode estar apenas em uso.
                    messages.Add("Não foi possível ler o estado agora (arquivo em uso). Feche outros programas e abra a página de novo.");
                    return new(RamStateLoadStatus.Unavailable, null, messages);
                }

                _blockSavesAfterCorruption = true;
                messages.Add("Nenhum estado íntegro está disponível. Os arquivos foram preservados e novas gravações serão bloqueadas nesta instância.");
                return new(RamStateLoadStatus.Corrupt, null, messages);
            }

            return new(RamStateLoadStatus.New,
                RamOptimizerState.CreateNew(_clock.UtcNow), messages);
        }
    }

    public void Save(RamOptimizerState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (Gate)
        {
            if (_blockSavesAfterCorruption)
                throw new InvalidOperationException("A gravação está bloqueada porque o estado existente está corrompido e não possui cópia íntegra.");

            state.UpdatedAtUtc = _clock.UtcNow;
            var errors = RamOptimizerStateValidator.Validate(state);
            if (errors.Count > 0)
                throw new InvalidOperationException("O estado não é válido: " + string.Join(" · ", errors));

            string directory = Path.GetDirectoryName(_filePath)
                ?? throw new InvalidOperationException("Não foi possível determinar a pasta do estado.");
            Directory.CreateDirectory(directory);

            string temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] json = SerializeEnvelope(state, writeIndented: true);
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(json);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(_filePath))
                    File.Replace(temporary, _filePath, _backupPath, ignoreMetadataErrors: true);
                else
                    File.Move(temporary, _filePath);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            }
        }
    }

    private static bool TryRead(string path, out RamOptimizerState? state, out string? error, out bool transient)
    {
        state = null;
        error = null;
        transient = false;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { error = "arquivo inexistente"; return false; }
            if (info.Length == 0) { error = "arquivo vazio"; return false; }
            if (info.Length > MaximumStateBytes) { error = "arquivo excede o limite de 8 MiB"; return false; }

            var envelope = JsonSerializer.Deserialize<RamStateEnvelope>(File.ReadAllText(path, Encoding.UTF8), CompactJson);
            if (envelope == null) { error = "conteúdo JSON vazio"; return false; }
            if (envelope.FormatVersion != CurrentFormatVersion)
            {
                error = $"versão do envelope {envelope.FormatVersion} não suportada";
                return false;
            }
            if (envelope.State == null) { error = "estado ausente no envelope"; return false; }
            if (string.IsNullOrWhiteSpace(envelope.Checksum) ||
                !string.Equals(envelope.Checksum, ComputeChecksum(envelope.State), StringComparison.OrdinalIgnoreCase))
            {
                error = "checksum SHA-256 não confere";
                return false;
            }

            var errors = RamOptimizerStateValidator.Validate(envelope.State);
            if (errors.Count > 0)
            {
                error = string.Join(" · ", errors);
                return false;
            }

            state = envelope.State;
            return true;
        }
        catch (IOException ex)
        {
            // Antivírus, OneDrive ou outro processo segurando o arquivo: é passageiro e não
            // significa que o conteúdo esteja corrompido.
            error = "arquivo em uso: " + ex.Message;
            transient = true;
            state = null;
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            error = "acesso negado: " + ex.Message;
            transient = true;
            state = null;
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = ex.Message;
            state = null;
            return false;
        }
    }

    private static byte[] SerializeEnvelope(RamOptimizerState state, bool writeIndented)
    {
        var envelope = new RamStateEnvelope
        {
            FormatVersion = CurrentFormatVersion,
            Checksum = ComputeChecksum(state),
            State = state,
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope, writeIndented ? IndentedJson : CompactJson);
    }

    private static string ComputeChecksum(RamOptimizerState state)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state, CompactJson)));

    private static JsonSerializerOptions CreateOptions(bool writeIndented)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = writeIndented,
            PropertyNameCaseInsensitive = false,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

internal sealed class RamStateEnvelope
{
    public int FormatVersion { get; set; } = RamJsonStateStore.CurrentFormatVersion;
    public string Checksum { get; set; } = "";
    public RamOptimizerState? State { get; set; }
}

/// <summary>Validação estrutural adicional ao checksum, inclusive para JSON modificado externamente.</summary>
internal static class RamOptimizerStateValidator
{
    public static IReadOnlyList<string> Validate(RamOptimizerState? state)
    {
        var errors = new List<string>();
        if (state == null) return new[] { "estado ausente" };

        if (state.SchemaVersion != RamOptimizerState.CurrentSchemaVersion)
            errors.Add($"versão do estado {state.SchemaVersion} não suportada");
        if (state.UpdatedAtUtc == default) errors.Add("data de atualização ausente");
        if (!Defined(state.Status)) errors.Add("estado da otimização desconhecido");
        if (state.SelectedProfile is { } selected && !Defined(selected)) errors.Add("perfil selecionado desconhecido");
        if (state.AppliedProfile is { } applied && !Defined(applied)) errors.Add("perfil aplicado desconhecido");

        if (state.Preferences is null) errors.Add("lista de preferências ausente");
        else
        {
            var profiles = new HashSet<RamProfileKind>();
            foreach (var preference in state.Preferences)
            {
                if (preference == null || !Defined(preference.Profile)) { errors.Add("preferência inválida"); continue; }
                if (!profiles.Add(preference.Profile)) errors.Add($"preferência duplicada para {preference.Profile}");
                if (preference.StartupIds is null) { errors.Add("lista de seleção ausente"); continue; }
                if (preference.StartupIds.Any(string.IsNullOrWhiteSpace)) errors.Add("identificador de inicialização vazio nas preferências");
                if (preference.StartupIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != preference.StartupIds.Count)
                    errors.Add($"seleção duplicada em {preference.Profile}");
            }
        }

        if (state.Changes is null) errors.Add("lista de alterações ausente");
        else
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var startupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var change in state.Changes)
            {
                ValidateChange(change, errors);
                if (change == null) continue;
                if (!string.IsNullOrWhiteSpace(change.Id) && !ids.Add(change.Id)) errors.Add($"alteração duplicada: {change.Id}");
                if (change.Identity != null && !string.IsNullOrWhiteSpace(change.Identity.Id) && !startupIds.Add(change.Identity.Id))
                    errors.Add($"alteração ativa duplicada para a entrada: {change.Identity.Id}");
            }
        }

        if (state.ActiveOperation != null)
        {
            ValidateOperation(state.ActiveOperation, errors);
            if (state.ActiveOperation.Status != RamOperationStatus.InProgress)
                errors.Add("a operação ativa não está marcada como InProgress");
        }

        if (state.History is null) errors.Add("histórico ausente");
        else
        {
            var operations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var operation in state.History)
            {
                ValidateOperation(operation, errors);
                if (operation != null && !string.IsNullOrWhiteSpace(operation.OperationId) && !operations.Add(operation.OperationId))
                    errors.Add($"operação duplicada no histórico: {operation.OperationId}");
            }
        }

        return errors.Take(30).ToList();
    }

    private static void ValidateOperation(RamOperationRecord? operation, List<string> errors)
    {
        if (operation == null) { errors.Add("operação nula"); return; }
        if (string.IsNullOrWhiteSpace(operation.OperationId)) errors.Add("operação sem identificador");
        if (!Defined(operation.Kind)) errors.Add("tipo de operação desconhecido");
        if (!Defined(operation.Status)) errors.Add("estado de operação desconhecido");
        if (operation.Profile is { } profile && !Defined(profile)) errors.Add("perfil da operação desconhecido");
        if (operation.StartedAtUtc == default) errors.Add("operação sem data de início");
        if (operation.Items is null) { errors.Add("itens da operação ausentes"); return; }
        foreach (var change in operation.Items) ValidateChange(change, errors);
    }

    private static void ValidateChange(RamStartupChange? change, List<string> errors)
    {
        if (change == null) { errors.Add("alteração nula"); return; }
        if (string.IsNullOrWhiteSpace(change.Id)) errors.Add("alteração sem identificador");
        if (string.IsNullOrWhiteSpace(change.OperationId)) errors.Add($"alteração {change.Id} sem operação");
        if (!Defined(change.Profile)) errors.Add($"perfil inválido na alteração {change.Id}");
        if (!Defined(change.Status)) errors.Add($"estado inválido na alteração {change.Id}");
        if (change.Identity == null) { errors.Add($"identidade ausente na alteração {change.Id}"); return; }
        if (string.IsNullOrWhiteSpace(change.Identity.Id)) errors.Add($"entrada sem identidade na alteração {change.Id}");
        if (!Defined(change.Identity.SourceKind)) errors.Add("origem de inicialização desconhecida");
        if (string.IsNullOrWhiteSpace(change.Identity.SourceFingerprint)) errors.Add("fingerprint da origem ausente");
        if (!ValidLocation(change.Identity.Approval)) errors.Add("local de StartupApproved inválido");
        ValidateSnapshot(change.Original, "original", errors);
        ValidateSnapshot(change.Applied, "aplicado", errors);
    }

    private static bool ValidLocation(RamRegistryLocation? location)
        => location != null && Defined(location.Hive) && Defined(location.View) &&
           !string.IsNullOrWhiteSpace(location.KeyPath) && !string.IsNullOrWhiteSpace(location.ValueName);

    private static void ValidateSnapshot(RamRegistrySnapshot? snapshot, string side, List<string> errors)
    {
        if (snapshot == null) { errors.Add($"snapshot {side} ausente"); return; }
        if (snapshot.ValueExisted && !snapshot.KeyExisted) errors.Add($"snapshot {side} contém valor sem chave");
        if (!snapshot.ValueExisted) return;
        if (string.IsNullOrWhiteSpace(snapshot.Kind)) errors.Add($"tipo ausente no snapshot {side}");
        if (snapshot.DataBase64 == null) { errors.Add($"bytes ausentes no snapshot {side}"); return; }
        try { _ = Convert.FromBase64String(snapshot.DataBase64); }
        catch (FormatException) { errors.Add($"bytes Base64 inválidos no snapshot {side}"); }
    }

    private static bool Defined<T>(T value) where T : struct, Enum
        => Enum.IsDefined(typeof(T), value);
}
