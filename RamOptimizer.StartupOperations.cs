namespace GuiTech;

public enum RamStartupOperationResultKind
{
    Applied,
    Restored,
    AlreadyRestored,
    Cancelled,
    ReadOnly,
    ExternalConflict,
    Failed,
    Uncertain,
}

public sealed class RamStartupPreview
{
    public string PreviewId { get; set; } = "";
    public RamProfileKind Profile { get; set; }
    public string DisplayName { get; set; } = "";
    public string Command { get; set; } = "";
    public RamStartupIdentity Identity { get; set; } = new();
    public RamRegistrySnapshot Original { get; set; } = new();
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed record RamStartupOperationResult(
    RamStartupOperationResultKind Kind,
    string Message,
    string? OperationId = null,
    string? ChangeId = null);

/// <summary>Prévia, desativação e restauração individuais, sempre dependentes de confirmação.</summary>
public sealed class RamOptimizerStartupService
{
    private const int HistoryLimit = 100;
    private readonly IRamStartupInventory _inventory;
    private readonly IRamRegistry _registry;
    private readonly IRamStateStore _store;
    private readonly IRamClock _clock;
    private readonly object _gate = new();

    public RamOptimizerStartupService(
        IRamStartupInventory inventory,
        IRamRegistry registry,
        IRamStateStore store,
        IRamClock clock)
    {
        _inventory = inventory;
        _registry = registry;
        _store = store;
        _clock = clock;
    }

    public RamStartupPreview CreatePreview(RamStartupItem item, RamProfileKind profile)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ = RamProfiles.GetPolicy(profile);
        if (!item.Eligible || item.Status != RamStartupItemStatus.Manageable ||
            item.Identity.SourceKind != RamStartupSourceKind.CurrentUserRun ||
            !RamStartupIdentityRules.IsWritableApproval(item.Identity.Approval))
            throw new InvalidOperationException("A entrada é somente para consulta e não pode ser alterada.");

        var evaluation = RamStartupBinaryFormat.Evaluate(item.ApprovalSnapshot);
        if (!evaluation.Valid || evaluation.State != RamStartupEnableState.Enabled)
            throw new InvalidOperationException("O estado atual não é um estado habilitado conhecido: " + evaluation.Reason);

        return new RamStartupPreview
        {
            PreviewId = Guid.NewGuid().ToString("N"),
            Profile = profile,
            DisplayName = item.DisplayName,
            Command = item.Command,
            Identity = CloneIdentity(item.Identity),
            Original = RamStartupBinaryFormat.Clone(item.ApprovalSnapshot!),
            CreatedAtUtc = _clock.UtcNow,
        };
    }

    public RamStartupOperationResult Disable(RamStartupPreview preview, bool confirmed)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!confirmed) return new(RamStartupOperationResultKind.Cancelled, "Operação cancelada: não houve confirmação.");

        lock (_gate)
        {
            string operationId = Guid.NewGuid().ToString("N");
            RamOptimizerState state;
            try { state = LoadUsableState(); }
            catch (Exception ex) { return new(RamStartupOperationResultKind.Failed, ex.Message, operationId); }

            var operation = NewOperation(operationId, RamOperationKind.ApplyProfile, preview.Profile);
            if (state.ActiveOperation != null)
                return Fail(state, operation, null, RamStartupOperationResultKind.Failed,
                    "Existe uma operação anterior pendente de revisão; nenhuma escrita foi realizada.");

            if (state.Changes.Any(c => string.Equals(c.Identity.Id, preview.Identity.Id, StringComparison.OrdinalIgnoreCase)))
                return Fail(state, operation, null, RamStartupOperationResultKind.ExternalConflict,
                    "Já existe um backup ativo para esta entrada; restaure ou revise essa operação antes de alterá-la novamente.");

            if (!TryReidentify(preview.Identity, out var current, out string? identityError))
                return Fail(state, operation, null, RamStartupOperationResultKind.ExternalConflict, identityError!);
            if (current.Status == RamStartupItemStatus.AccessDenied)
                return Fail(state, operation, null, RamStartupOperationResultKind.Failed,
                    "Não foi possível reler a entrada ou seu estado: " + current.IneligibilityReason);
            if (!current.Eligible || current.Status != RamStartupItemStatus.Manageable)
                return Fail(state, operation, null, RamStartupOperationResultKind.ReadOnly,
                    "A entrada deixou de ser gerenciável; nenhuma escrita foi realizada.");

            if (!TryReadEnabled(preview.Identity.Approval, out var original, out string? readError))
                return Fail(state, operation, null, RamStartupOperationResultKind.Failed, readError!);
            if (!RamStartupBinaryFormat.Equal(original, preview.Original))
                return Fail(state, operation, null, RamStartupOperationResultKind.ExternalConflict,
                    "O valor StartupApproved mudou depois da prévia; a alteração foi cancelada.");

            var expected = RamStartupBinaryFormat.CreateDisabled(_clock.UtcNow);
            var change = NewChange(operationId, preview, original, expected);
            operation.Items.Add(change);
            change.Status = RamChangeStatus.Planned;

            try { PersistAndVerifyJournal(state, operation); }
            catch (Exception ex)
            {
                return new(RamStartupOperationResultKind.Failed,
                    "O backup/diário não foi confirmado; nenhuma escrita foi realizada: " + ex.Message,
                    operationId, change.Id);
            }

            // Revalida depois da persistência, reduzindo a janela entre prévia e escrita.
            if (!TryReidentify(preview.Identity, out current, out identityError) || !current.Eligible)
                return Fail(state, operation, change, RamStartupOperationResultKind.ExternalConflict,
                    "A origem mudou depois da gravação do diário; nenhuma escrita foi realizada.");
            try
            {
                var beforeWrite = _registry.Read(preview.Identity.Approval);
                if (!RamStartupBinaryFormat.Equal(beforeWrite, original))
                    return Fail(state, operation, change, RamStartupOperationResultKind.ExternalConflict,
                        "StartupApproved mudou imediatamente antes da escrita; o item foi cancelado.");
            }
            catch (Exception ex)
            {
                return Fail(state, operation, change, RamStartupOperationResultKind.Failed,
                    "Falha na leitura imediatamente anterior à escrita: " + ex.Message);
            }

            try { _registry.WriteBinary(preview.Identity.Approval, Bytes(expected)); }
            catch (Exception ex)
            {
                return ResolveUncertainWrite(state, operation, change, expected,
                    "Falha na escrita: " + ex.Message);
            }

            return VerifyDisabled(state, operation, current, change, expected);
        }
    }

    public RamStartupOperationResult Restore(string changeId, bool confirmed)
    {
        if (string.IsNullOrWhiteSpace(changeId)) throw new ArgumentException("Alteração não informada.", nameof(changeId));
        if (!confirmed) return new(RamStartupOperationResultKind.Cancelled, "Restauração cancelada: não houve confirmação.");

        lock (_gate)
        {
            string operationId = Guid.NewGuid().ToString("N");
            RamOptimizerState state;
            try { state = LoadUsableState(); }
            catch (Exception ex) { return new(RamStartupOperationResultKind.Failed, ex.Message, operationId, changeId); }

            var operation = NewOperation(operationId, RamOperationKind.Restore, null);
            if (state.ActiveOperation != null)
                return Fail(state, operation, null, RamStartupOperationResultKind.Failed,
                    "Existe uma operação anterior pendente de revisão; nenhuma escrita foi realizada.");

            var matches = state.Changes.Where(c => string.Equals(c.Id, changeId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1)
                return Fail(state, operation, null, RamStartupOperationResultKind.Failed,
                    "O backup da alteração não foi encontrado ou é ambíguo.", changeId);
            var change = matches[0];
            operation.Profile = change.Profile;
            operation.Items.Add(change);

            if (!ValidBackup(change, out string? backupError))
            {
                change.Status = RamChangeStatus.Failed;
                return Fail(state, operation, change, RamStartupOperationResultKind.Failed, backupError!);
            }
            if (!TryReidentify(change.Identity, out var currentItem, out string? identityError))
            {
                change.Status = RamChangeStatus.ExternalConflict;
                return Fail(state, operation, change, RamStartupOperationResultKind.ExternalConflict, identityError!);
            }

            RamRegistrySnapshot current;
            try { current = _registry.Read(change.Identity.Approval); }
            catch (Exception ex)
            {
                return Fail(state, operation, change, RamStartupOperationResultKind.Failed,
                    "Não foi possível ler o estado atual para restaurar: " + ex.Message);
            }

            if (RamStartupBinaryFormat.Equal(current, change.Original))
                return CompleteAlreadyRestored(state, operation, change);

            if (!RamStartupBinaryFormat.Equal(current, change.Applied))
            {
                change.Status = RamChangeStatus.ExternalConflict;
                change.Error = "O estado atual não corresponde ao aplicado pelo RAM Optimizer.";
                return Fail(state, operation, change, RamStartupOperationResultKind.ExternalConflict,
                    "Restauração recusada: o valor foi alterado externamente e foi preservado.");
            }

            try { PersistAndVerifyJournal(state, operation); }
            catch (Exception ex)
            {
                return new(RamStartupOperationResultKind.Failed,
                    "O diário da restauração não foi confirmado; nenhuma escrita foi realizada: " + ex.Message,
                    operationId, change.Id);
            }

            if (!TryReidentify(change.Identity, out currentItem, out identityError))
            {
                change.Status = RamChangeStatus.ExternalConflict;
                return Fail(state, operation, change, RamStartupOperationResultKind.ExternalConflict, identityError!);
            }
            try
            {
                current = _registry.Read(change.Identity.Approval);
                if (!RamStartupBinaryFormat.Equal(current, change.Applied))
                {
                    change.Status = RamChangeStatus.ExternalConflict;
                    return Fail(state, operation, change, RamStartupOperationResultKind.ExternalConflict,
                        "O valor mudou depois do diário; a restauração foi cancelada sem sobrescrevê-lo.");
                }
            }
            catch (Exception ex)
            {
                return Fail(state, operation, change, RamStartupOperationResultKind.Failed,
                    "Falha na leitura imediatamente anterior à restauração: " + ex.Message);
            }

            try
            {
                if (change.Original.ValueExisted)
                    _registry.WriteBinary(change.Identity.Approval, Bytes(change.Original));
                else
                    _registry.DeleteValue(change.Identity.Approval);
            }
            catch (Exception ex)
            {
                return ResolveUncertainRestore(state, operation, change,
                    "Falha na escrita da restauração: " + ex.Message);
            }

            return VerifyRestored(state, operation, change);
        }
    }

    private RamStartupOperationResult VerifyDisabled(
        RamOptimizerState state,
        RamOperationRecord operation,
        RamStartupItem sourceItem,
        RamStartupChange change,
        RamRegistrySnapshot expected)
    {
        RamRegistrySnapshot actual;
        try { actual = _registry.Read(change.Identity.Approval); }
        catch (Exception ex) { return Uncertain(state, operation, change, "A escrita ocorreu, mas a leitura posterior falhou: " + ex.Message); }

        if (!RamStartupBinaryFormat.Equal(actual, expected))
            return Uncertain(state, operation, change,
                "A verificação posterior encontrou um valor diferente do esperado; nenhuma nova escrita foi tentada.");
        if (!TryReidentify(change.Identity, out _, out string? identityError))
            return Uncertain(state, operation, change, "O valor foi confirmado, mas a origem mudou durante a verificação: " + identityError);

        change.Status = RamChangeStatus.Applied;
        change.AppliedAtUtc = _clock.UtcNow;
        change.VerifiedAtUtc = _clock.UtcNow;
        change.Error = null;
        state.Changes.RemoveAll(c => string.Equals(c.Identity.Id, change.Identity.Id, StringComparison.OrdinalIgnoreCase));
        state.Changes.Add(change);
        state.AppliedProfile = change.Profile;
        state.Status = RamOptimizerStatus.RestartPending;
        state.RestartPending = true;
        state.LastError = null;
        operation.Status = RamOperationStatus.Succeeded;
        operation.CompletedAtUtc = _clock.UtcNow;
        state.ActiveOperation = null;
        AddHistory(state, operation);

        try { _store.Save(state); }
        catch (Exception ex)
        {
            return new(RamStartupOperationResultKind.Uncertain,
                "A desativação foi verificada, mas o resultado final não pôde ser persistido: " + ex.Message,
                operation.OperationId, change.Id);
        }
        return new(RamStartupOperationResultKind.Applied,
            "Entrada desativada e verificada. O efeito ocorrerá no próximo logon ou reinicialização; nenhum processo foi encerrado.",
            operation.OperationId, change.Id);
    }

    private RamStartupOperationResult VerifyRestored(
        RamOptimizerState state, RamOperationRecord operation, RamStartupChange change)
    {
        try
        {
            var current = _registry.Read(change.Identity.Approval);
            if (!change.Original.KeyExisted && !current.ValueExisted && current.KeyExisted)
            {
                _registry.DeleteKeyIfEmpty(change.Identity.Approval);
                current = _registry.Read(change.Identity.Approval);
            }

            if (!RamStartupBinaryFormat.Equal(current, change.Original))
                return Uncertain(state, operation, change,
                    "A restauração não pôde ser confirmada; nenhum dado externo foi sobrescrito.");
            if (!TryReidentify(change.Identity, out _, out string? identityError))
                return Uncertain(state, operation, change, "A origem mudou durante a verificação da restauração: " + identityError);
        }
        catch (Exception ex)
        {
            return Uncertain(state, operation, change, "A verificação da restauração falhou: " + ex.Message);
        }

        change.Status = RamChangeStatus.Restored;
        change.VerifiedAtUtc = _clock.UtcNow;
        state.Changes.RemoveAll(c => string.Equals(c.Id, change.Id, StringComparison.OrdinalIgnoreCase));
        operation.Status = RamOperationStatus.Restored;
        operation.CompletedAtUtc = _clock.UtcNow;
        state.ActiveOperation = null;
        state.Status = state.Changes.Count == 0 ? RamOptimizerStatus.Restored : RamOptimizerStatus.RestartPending;
        state.RestartPending = state.Changes.Count > 0;
        state.AppliedProfile = state.Changes.Count == 0 ? null : state.Changes[^1].Profile;
        state.LastError = null;
        AddHistory(state, operation);

        try { _store.Save(state); }
        catch (Exception ex)
        {
            return new(RamStartupOperationResultKind.Uncertain,
                "A restauração foi verificada, mas o resultado final não pôde ser persistido: " + ex.Message,
                operation.OperationId, change.Id);
        }
        return new(RamStartupOperationResultKind.Restored,
            "Estado original restaurado e verificado somente nesta entrada.", operation.OperationId, change.Id);
    }

    private RamStartupOperationResult CompleteAlreadyRestored(
        RamOptimizerState state, RamOperationRecord operation, RamStartupChange change)
    {
        change.Status = RamChangeStatus.Restored;
        change.VerifiedAtUtc = _clock.UtcNow;
        state.Changes.RemoveAll(c => string.Equals(c.Id, change.Id, StringComparison.OrdinalIgnoreCase));
        state.Status = state.Changes.Count == 0 ? RamOptimizerStatus.Restored : RamOptimizerStatus.RestartPending;
        state.RestartPending = state.Changes.Count > 0;
        state.AppliedProfile = state.Changes.Count == 0 ? null : state.Changes[^1].Profile;
        operation.Status = RamOperationStatus.Restored;
        operation.CompletedAtUtc = _clock.UtcNow;
        AddHistory(state, operation);
        try { _store.Save(state); }
        catch (Exception ex)
        {
            return new(RamStartupOperationResultKind.Uncertain,
                "O estado original já estava presente, mas a atualização do histórico falhou: " + ex.Message,
                operation.OperationId, change.Id);
        }
        return new(RamStartupOperationResultKind.AlreadyRestored,
            "O valor já estava no estado original; nenhuma escrita foi necessária.", operation.OperationId, change.Id);
    }

    private RamStartupOperationResult ResolveUncertainWrite(
        RamOptimizerState state, RamOperationRecord operation, RamStartupChange change, RamRegistrySnapshot expected, string error)
    {
        try
        {
            var current = _registry.Read(change.Identity.Approval);
            if (RamStartupBinaryFormat.Equal(current, change.Original))
                return Fail(state, operation, change, RamStartupOperationResultKind.Failed,
                    error + " O estado original foi confirmado; nenhuma alteração permaneceu.");
        }
        catch { }
        return Uncertain(state, operation, change,
            error + " Não foi possível comprovar o estado final; nenhuma nova escrita foi tentada.");
    }

    private RamStartupOperationResult ResolveUncertainRestore(
        RamOptimizerState state, RamOperationRecord operation, RamStartupChange change, string error)
    {
        try
        {
            var current = _registry.Read(change.Identity.Approval);
            if (RamStartupBinaryFormat.Equal(current, change.Applied))
                return Fail(state, operation, change, RamStartupOperationResultKind.Failed,
                    error + " O estado aplicado anterior permanece confirmado.");
        }
        catch { }
        return Uncertain(state, operation, change,
            error + " O resultado é incerto e não será sobrescrito automaticamente.");
    }

    private RamStartupOperationResult Uncertain(
        RamOptimizerState state, RamOperationRecord operation, RamStartupChange change, string message)
    {
        change.Status = RamChangeStatus.Uncertain;
        change.Error = message;
        state.Changes.RemoveAll(c => string.Equals(c.Id, change.Id, StringComparison.OrdinalIgnoreCase));
        state.Changes.Add(change);
        state.Status = RamOptimizerStatus.Error;
        state.LastError = message;
        state.ActiveOperation = null;
        operation.Status = RamOperationStatus.Uncertain;
        operation.CompletedAtUtc = _clock.UtcNow;
        operation.Error = message;
        AddHistory(state, operation);
        try { _store.Save(state); }
        catch (Exception ex) { message += " A gravação do diagnóstico também falhou: " + ex.Message; }
        return new(RamStartupOperationResultKind.Uncertain, message, operation.OperationId, change.Id);
    }

    private RamStartupOperationResult Fail(
        RamOptimizerState state,
        RamOperationRecord operation,
        RamStartupChange? change,
        RamStartupOperationResultKind kind,
        string message,
        string? changeId = null)
    {
        if (change != null && change.Status != RamChangeStatus.ExternalConflict)
        {
            change.Status = RamChangeStatus.Failed;
            change.Error = message;
        }
        operation.Status = RamOperationStatus.Failed;
        operation.CompletedAtUtc = _clock.UtcNow;
        operation.Error = message;
        state.ActiveOperation = null;
        state.Status = RamOptimizerStatus.Error;
        state.LastError = message;
        AddHistory(state, operation);
        try { _store.Save(state); }
        catch (Exception ex) { message += " O diagnóstico também não pôde ser persistido: " + ex.Message; }
        return new(kind, message, operation.OperationId, changeId ?? change?.Id);
    }

    private void PersistAndVerifyJournal(RamOptimizerState state, RamOperationRecord operation)
    {
        state.ActiveOperation = operation;
        _store.Save(state);
        var loaded = _store.Load();
        if (!loaded.Usable || loaded.State!.ActiveOperation == null ||
            loaded.State.ActiveOperation.OperationId != operation.OperationId)
            throw new InvalidOperationException("A releitura não confirmou o diário da operação.");

        var expectedItems = operation.Items;
        var actualItems = loaded.State.ActiveOperation.Items;
        if (actualItems.Count != expectedItems.Count) throw new InvalidOperationException("A releitura do backup divergiu.");
        for (int i = 0; i < expectedItems.Count; i++)
        {
            if (!RamStartupBinaryFormat.Equal(actualItems[i].Original, expectedItems[i].Original) ||
                !RamStartupBinaryFormat.Equal(actualItems[i].Applied, expectedItems[i].Applied) ||
                !RamStartupIdentityRules.SameIdentity(actualItems[i].Identity, expectedItems[i].Identity))
                throw new InvalidOperationException("O backup relido não corresponde à identidade e aos snapshots planejados.");
        }
    }

    private RamOptimizerState LoadUsableState()
    {
        var loaded = _store.Load();
        if (!loaded.Usable)
            throw new InvalidOperationException("O estado do RAM Optimizer não está íntegro: " + string.Join(" · ", loaded.Messages));
        return loaded.State!;
    }

    private bool TryReidentify(RamStartupIdentity identity, out RamStartupItem current, out string? error)
    {
        current = null!;
        error = null;
        try
        {
            var matches = _inventory.List().Where(i => string.Equals(i.Identity.Id, identity.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1)
            {
                error = matches.Count == 0 ? "A entrada original não foi encontrada." : "A identidade está duplicada ou ambígua.";
                return false;
            }
            if (!RamStartupIdentityRules.SameIdentity(identity, matches[0].Identity))
            {
                error = "A origem ou o fingerprint mudou; a entrada não é mais a mesma.";
                return false;
            }
            current = matches[0];
            return true;
        }
        catch (Exception ex)
        {
            error = "Falha ao reidentificar a entrada: " + ex.Message;
            return false;
        }
    }

    private bool TryReadEnabled(RamRegistryLocation location, out RamRegistrySnapshot snapshot, out string? error)
    {
        snapshot = null!;
        error = null;
        try
        {
            snapshot = _registry.Read(location);
            var evaluation = RamStartupBinaryFormat.Evaluate(snapshot);
            if (!evaluation.Valid || evaluation.State != RamStartupEnableState.Enabled)
            {
                error = "O estado atual não é habilitado e conhecido: " + evaluation.Reason;
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = "Não foi possível ler e validar o estado original: " + ex.Message;
            return false;
        }
    }

    private static bool ValidBackup(RamStartupChange change, out string? error)
    {
        error = null;
        if (change.Identity == null || !RamStartupIdentityRules.IsWritableApproval(change.Identity.Approval))
        {
            error = "A identidade ou o escopo do backup não permite restauração.";
            return false;
        }
        var original = RamStartupBinaryFormat.Evaluate(change.Original);
        var applied = RamStartupBinaryFormat.Evaluate(change.Applied);
        if (!original.Valid || original.State != RamStartupEnableState.Enabled)
        {
            error = "O backup original está corrompido ou não representa um estado habilitado conhecido.";
            return false;
        }
        if (!applied.Valid || applied.State != RamStartupEnableState.Disabled || applied.MissingValue)
        {
            error = "O estado aplicado no backup está corrompido ou não representa uma desativação.";
            return false;
        }
        return true;
    }

    private RamOperationRecord NewOperation(string id, RamOperationKind kind, RamProfileKind? profile)
        => new() { OperationId = id, Kind = kind, Profile = profile, StartedAtUtc = _clock.UtcNow };

    private static RamStartupChange NewChange(
        string operationId, RamStartupPreview preview, RamRegistrySnapshot original, RamRegistrySnapshot expected)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            OperationId = operationId,
            Profile = preview.Profile,
            Identity = CloneIdentity(preview.Identity),
            Original = RamStartupBinaryFormat.Clone(original),
            Applied = RamStartupBinaryFormat.Clone(expected),
            Status = RamChangeStatus.Planned,
        };

    private static byte[] Bytes(RamRegistrySnapshot snapshot)
    {
        if (!RamStartupBinaryFormat.TryGetBytes(snapshot, out byte[]? bytes) || bytes == null)
            throw new InvalidOperationException("O snapshot não contém bytes válidos.");
        return (byte[])bytes.Clone();
    }

    private static RamStartupIdentity CloneIdentity(RamStartupIdentity source) => new()
    {
        Id = source.Id,
        SourceKind = source.SourceKind,
        Source = CloneLocation(source.Source),
        Approval = CloneLocation(source.Approval)!,
        StartupFilePath = source.StartupFilePath,
        SourceFingerprint = source.SourceFingerprint,
    };

    private static RamRegistryLocation? CloneLocation(RamRegistryLocation? source) => source == null ? null : new()
    {
        Hive = source.Hive,
        View = source.View,
        KeyPath = source.KeyPath,
        ValueName = source.ValueName,
    };

    internal static void AddHistory(RamOptimizerState state, RamOperationRecord operation)
    {
        state.History.RemoveAll(o => string.Equals(o.OperationId, operation.OperationId, StringComparison.OrdinalIgnoreCase));
        state.History.Add(operation);
        if (state.History.Count > HistoryLimit)
            state.History.RemoveRange(0, state.History.Count - HistoryLimit);
    }
}
