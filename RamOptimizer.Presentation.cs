namespace GuiTech;

public sealed record RamStartupGroup(string Name, IReadOnlyList<RamStartupItem> Items);

/// <summary>
/// Estado e ciclo de vida da página, sem dependência de WPF. Não possui timer nem monitoramento
/// permanente. Toda escrita transacional continua exclusivamente no serviço da D3.
/// </summary>
public sealed class RamOptimizerPageController : IDisposable
{
    private readonly IRamMemorySource _memory;
    private readonly IRamProcessInventory _processes;
    private readonly IRamStartupInventory _startupInventory;
    private readonly IRamStateStore _store;
    private readonly IRamClock _clock;
    private readonly RamOptimizerStartupService _startupService;
    private CancellationTokenSource? _collectionCts;
    private int _generation;
    private int _metricsBusy;
    private int _processBusy;
    private int _startupBusy;
    private int _operationBusy;
    private IReadOnlyList<RamStartupItem> _startupItems = Array.Empty<RamStartupItem>();
    private bool _disposed;

    public RamOptimizerPageController(
        IRamMemorySource memory,
        IRamProcessInventory processes,
        IRamStartupInventory startupInventory,
        IRamRegistry registry,
        IRamStateStore store,
        IRamClock clock)
    {
        _memory = memory;
        _processes = processes;
        _startupInventory = startupInventory;
        _store = store;
        _clock = clock;
        _startupService = new RamOptimizerStartupService(startupInventory, registry, store, clock);
        State = RamOptimizerState.CreateNew(clock.UtcNow);
    }

    public bool IsActive { get; private set; }
    public bool StateReadOnly { get; private set; }
    public bool ProcessSortDescending { get; private set; } = true;
    public RamMetricsSnapshot? Metrics { get; private set; }
    public RamOptimizerState State { get; private set; }
    public RamProfileKind SelectedProfile { get; private set; } = RamProfileKind.Balanced8;
    public RamProfileKind? RecommendedProfile { get; private set; }
    public RamStartupItem? SelectedStartupItem { get; private set; }
    public RamStartupPreview? CurrentPreview { get; private set; }
    public IReadOnlyList<RamProcessMemoryInfo> Processes { get; private set; } = Array.Empty<RamProcessMemoryInfo>();
    public IReadOnlyList<RamStartupGroup> StartupGroups { get; private set; } = Array.Empty<RamStartupGroup>();
    public IReadOnlyList<RamOperationRecord> History => State.History.AsEnumerable().Reverse().ToList();
    public string? Notice { get; private set; }
    public string? Error { get; private set; }
    public string? LastOperationMessage { get; private set; }
    public bool MetricsBusy => _metricsBusy != 0;
    public bool ProcessesBusy => _processBusy != 0;
    public bool StartupBusy => _startupBusy != 0;
    public bool OperationBusy => _operationBusy != 0;
    public bool CanPreviewSelected => SelectedStartupItem?.Eligible == true && !StateReadOnly && !OperationBusy;

    public async Task EnterAsync()
    {
        ThrowIfDisposed();
        if (IsActive) return;
        IsActive = true;
        _generation++;
        _collectionCts?.Cancel();
        _collectionCts?.Dispose();
        _collectionCts = new CancellationTokenSource();
        Error = null;
        LoadState();
        await RefreshAllAsync();
    }

    public void Leave()
    {
        if (!IsActive) return;
        IsActive = false;
        _generation++;
        _collectionCts?.Cancel();
        SelectedStartupItem = null;
        CurrentPreview = null;
    }

    public async Task RefreshAllAsync()
    {
        if (!IsActive) return;
        await Task.WhenAll(RefreshMetricsAsync(), RefreshProcessesAsync(), RefreshStartupAsync());
    }

    public async Task RefreshMetricsAsync()
    {
        if (!IsActive || Interlocked.Exchange(ref _metricsBusy, 1) != 0) return;
        int generation = _generation;
        var token = _collectionCts!.Token;
        try
        {
            var metrics = await Task.Run(() => _memory.Read(), token);
            if (!ShouldApply(generation)) return;
            Metrics = metrics;
            if (RamProfiles.TryRecommend(metrics.InstalledBytes, out var recommended))
            {
                RecommendedProfile = recommended;
                if (State.SelectedProfile == null) SelectedProfile = recommended;
            }
            else RecommendedProfile = null;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ShouldApply(generation)) Error = "Não foi possível coletar as métricas: " + ex.Message;
        }
        finally { Interlocked.Exchange(ref _metricsBusy, 0); }
    }

    public async Task RefreshProcessesAsync()
    {
        if (!IsActive || Interlocked.Exchange(ref _processBusy, 1) != 0) return;
        int generation = _generation;
        var token = _collectionCts!.Token;
        try
        {
            var processes = await Task.Run(() => _processes.ReadTop(50), token);
            if (!ShouldApply(generation)) return;
            Processes = SortProcesses(processes, ProcessSortDescending);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ShouldApply(generation))
            {
                Processes = Array.Empty<RamProcessMemoryInfo>();
                Error = "Não foi possível coletar os processos: " + ex.Message;
            }
        }
        finally { Interlocked.Exchange(ref _processBusy, 0); }
    }

    public async Task RefreshStartupAsync()
    {
        if (!IsActive || Interlocked.Exchange(ref _startupBusy, 1) != 0) return;
        int generation = _generation;
        var token = _collectionCts!.Token;
        try
        {
            var items = await Task.Run(() => _startupInventory.List(), token);
            if (!ShouldApply(generation)) return;
            _startupItems = items;
            StartupGroups = BuildGroups(items, SelectedProfile);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ShouldApply(generation)) Error = "Não foi possível ler a inicialização: " + ex.Message;
        }
        finally { Interlocked.Exchange(ref _startupBusy, 0); }
    }

    public void SelectProfile(RamProfileKind profile)
    {
        ThrowIfDisposed();
        _ = RamProfiles.GetPolicy(profile);
        if (StateReadOnly) throw new InvalidOperationException("A seleção não pode ser persistida porque o estado está corrompido.");

        var previous = SelectedProfile;
        var previousPersisted = State.SelectedProfile;
        try
        {
            SelectedProfile = profile;
            State.SelectedProfile = profile;
            State.AppliedProfile = profile; // perfil aplicado fica visível no campo "APLICADO"
            _store.Save(State); // somente JSON; nenhuma configuração do Windows é alterada
            StartupGroups = BuildGroups(_startupItems, profile);
        }
        catch
        {
            SelectedProfile = previous;
            State.SelectedProfile = previousPersisted;
            State.AppliedProfile = previousPersisted;
            throw;
        }
    }

    public void SelectStartupItem(RamStartupItem? item)
    {
        SelectedStartupItem = item;
        CurrentPreview = null;
    }

    public void SetProcessSort(bool descending)
    {
        ProcessSortDescending = descending;
        Processes = SortProcesses(Processes, descending);
    }

    public RamStartupPreview CreateSelectedPreview()
    {
        if (SelectedStartupItem == null) throw new InvalidOperationException("Selecione uma entrada gerenciável.");
        CurrentPreview = _startupService.CreatePreview(SelectedStartupItem, SelectedProfile);
        return CurrentPreview;
    }

    public void CancelPreview() => CurrentPreview = null;

    public async Task<RamStartupOperationResult> ConfirmPreviewAsync(bool confirmed)
    {
        var preview = CurrentPreview ?? throw new InvalidOperationException("Não há uma prévia para confirmar.");
        if (!confirmed)
        {
            CurrentPreview = null;
            return _startupService.Disable(preview, confirmed: false);
        }
        return await RunOperationAsync(() => _startupService.Disable(preview, confirmed: true));
    }

    public async Task<RamStartupOperationResult> RestoreChangeAsync(string changeId, bool confirmed)
    {
        if (!confirmed) return _startupService.Restore(changeId, confirmed: false);
        return await RunOperationAsync(() => _startupService.Restore(changeId, confirmed: true));
    }

    public async Task<RamStartupOperationResult> RestoreAllChangesAsync(bool confirmed)
    {
        if (!confirmed)
            return new(RamStartupOperationResultKind.Cancelled, "Restauração cancelada: não houve confirmação.");

        var changes = State.Changes.ToList();
        if (changes.Count == 0)
            return new(RamStartupOperationResultKind.Restored, "Não há alterações para reverter.");

        var lastResult = new RamStartupOperationResult(RamStartupOperationResultKind.Restored, "Todas as alterações foram revertidas.");
        foreach (var change in changes)
        {
            lastResult = await RestoreChangeAsync(change.Id, true);
            if (lastResult.Kind == RamStartupOperationResultKind.Failed ||
                lastResult.Kind == RamStartupOperationResultKind.ExternalConflict)
                break;
        }
        return lastResult;
    }

    private async Task<RamStartupOperationResult> RunOperationAsync(Func<RamStartupOperationResult> operation)
    {
        if (Interlocked.Exchange(ref _operationBusy, 1) != 0)
            return new(RamStartupOperationResultKind.Failed, "Já existe uma operação individual em andamento.");
        try
        {
            var result = await Task.Run(operation);
            LastOperationMessage = result.Message;
            if (result.Kind != RamStartupOperationResultKind.Cancelled) LoadState();
            CurrentPreview = null;
            if (IsActive)
            {
                await RefreshStartupAsync();
                await RefreshMetricsAsync();
            }
            return result;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return new(RamStartupOperationResultKind.Failed, ex.Message);
        }
        finally { Interlocked.Exchange(ref _operationBusy, 0); }
    }

    private void LoadState()
    {
        var loaded = _store.Load();
        if (loaded.Usable)
        {
            State = loaded.State!;
            StateReadOnly = false;
            if (State.SelectedProfile is { } profile) SelectedProfile = RamProfiles.SelectManually(profile);
            if (loaded.Status == RamStateLoadStatus.Recovered)
                Notice = string.Join(" · ", loaded.Messages);
        }
        else
        {
            State = RamOptimizerState.CreateNew(_clock.UtcNow);
            StateReadOnly = true;
            Error = string.Join(" · ", loaded.Messages);
        }
    }

    private bool ShouldApply(int generation) => IsActive && !_disposed && generation == _generation;

    private static IReadOnlyList<RamProcessMemoryInfo> SortProcesses(
        IEnumerable<RamProcessMemoryInfo> processes, bool descending)
    {
        return descending
            ? processes.OrderByDescending(p => p.WorkingSetBytes.HasValue)
                .ThenByDescending(p => p.WorkingSetBytes)
                .ThenBy(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase).ToList()
            : processes.OrderByDescending(p => p.WorkingSetBytes.HasValue)
                .ThenBy(p => p.WorkingSetBytes)
                .ThenBy(p => p.ProcessName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static IReadOnlyList<RamStartupGroup> BuildGroups(
        IEnumerable<RamStartupItem> items, RamProfileKind profile)
    {
        var materialized = items.ToList();
        var definitions = new[]
        {
            new { Name = "HKCU Run", Kinds = new[] { RamStartupSourceKind.CurrentUserRun } },
            new { Name = "HKCU RunOnce", Kinds = new[] { RamStartupSourceKind.CurrentUserRunOnce } },
            new { Name = "HKLM Run", Kinds = new[] { RamStartupSourceKind.MachineRun, RamStartupSourceKind.MachineRun32 } },
            new { Name = "HKLM RunOnce", Kinds = new[] { RamStartupSourceKind.MachineRunOnce, RamStartupSourceKind.MachineRunOnce32 } },
            new { Name = "Startup do usuário", Kinds = new[] { RamStartupSourceKind.CurrentUserStartupFolder } },
            new { Name = "Startup comum", Kinds = new[] { RamStartupSourceKind.CommonStartupFolder } },
        };

        var groups = new List<RamStartupGroup>();
        foreach (var definition in definitions)
        {
            var matching = materialized.Where(i => definition.Kinds.Contains(i.Identity.SourceKind));
            IOrderedEnumerable<RamStartupItem>? ordered = profile switch
            {
                RamProfileKind.Essential4 => matching.OrderByDescending(i => i.Eligible)
                    .ThenByDescending(i => i.WorkingSetBytes.HasValue)
                    .ThenByDescending(i => i.WorkingSetBytes)
                    .ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase),
                RamProfileKind.Balanced8 => matching.OrderByDescending(i => i.WorkingSetBytes.HasValue)
                    .ThenByDescending(i => i.WorkingSetBytes)
                    .ThenByDescending(i => i.Eligible)
                    .ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase),
                _ => matching.OrderBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            };
            var list = ordered.ToList();
            if (list.Count > 0) groups.Add(new RamStartupGroup(definition.Name, list));
        }
        return groups;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsActive = false;
        _generation++;
        _collectionCts?.Cancel();
        _collectionCts?.Dispose();
    }
}
