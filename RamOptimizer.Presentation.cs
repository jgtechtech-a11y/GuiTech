using System.IO;

namespace GuiTech;

public sealed record RamStartupGroup(string Name, IReadOnlyList<RamStartupItem> Items);

/// <summary>Categoria de risco de uma ação do fluxo "Aplicar otimização".</summary>
public enum RamOptimizationCategory
{
    /// <summary>Segura e reversível dentro da política do perfil selecionado: executa no fluxo
    /// que o usuário iniciou e cujo escopo foi apresentado.</summary>
    A,
    /// <summary>Exige confirmação específica do usuário antes de executar.</summary>
    B,
    /// <summary>Proibida neste fluxo (somente leitura, não gerenciável ou fora do limite de escrita).</summary>
    C,
}

public sealed record RamOptimizationPlanItem(RamStartupItem Item, RamOptimizationCategory Category, string Reason);

/// <summary>Escopo congelado da aplicação: perfil escolhido pelo usuário (nunca trocado pelo
/// recomendado), métricas do momento e cada item classificado.</summary>
public sealed record RamOptimizationPlan(
    RamProfileKind Profile,
    bool SelectedDiffersFromRecommended,
    RamMetricsSnapshot? MetricsBefore,
    IReadOnlyList<RamOptimizationPlanItem> Items)
{
    public int CountA => Items.Count(i => i.Category == RamOptimizationCategory.A);
    public int CountB => Items.Count(i => i.Category == RamOptimizationCategory.B);
    public int CountC => Items.Count(i => i.Category == RamOptimizationCategory.C);
    public int ExecutableCount => CountA + CountB;
}

public sealed record RamOptimizationItemOutcome(string DisplayName, RamOptimizationCategory Category, string Detail);

public sealed record RamOptimizationResult(
    IReadOnlyList<string> Applied,
    IReadOnlyList<RamOptimizationItemOutcome> Failed,
    IReadOnlyList<RamOptimizationItemOutcome> Skipped,
    bool Cancelled,
    bool Busy,
    bool RestartRequired,
    RamMetricsSnapshot? MetricsBefore,
    RamMetricsSnapshot? MetricsAfter,
    string Message);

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
            EnrichStartupWorkingSets();
            StartupGroups = BuildGroups(_startupItems, SelectedProfile);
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
            EnrichStartupWorkingSets();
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
        // A operação em andamento grava o diário de reversão no mesmo arquivo. Salvar aqui um
        // instantâneo anterior apagaria esse diário e a entrada desativada ficaria sem volta.
        if (OperationBusy) throw new InvalidOperationException("Aguarde a operação atual terminar.");

        var previous = SelectedProfile;
        var previousPersisted = State.SelectedProfile;
        var previousApplied = State.AppliedProfile;
        try
        {
            SelectedProfile = profile;
            State.SelectedProfile = profile;
            _store.Save(State); // somente JSON; nenhuma configuração do Windows é alterada
            StartupGroups = BuildGroups(_startupItems, profile);
            Error = null;
        }
        catch
        {
            SelectedProfile = previous;
            State.SelectedProfile = previousPersisted;
            State.AppliedProfile = previousApplied;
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

    /// <summary>
    /// Classifica os itens de inicialização para o botão principal, respeitando o perfil
    /// selecionado pelo usuário (o recomendado só é informado, nunca imposto):
    /// Essencial classifica gerenciáveis como A (revisão ampla); Equilibrado só com consumo
    /// medido nesta amostra; Desempenho não tem A — tudo executável é B. Fora de
    /// HKCU Run gerenciável é sempre C (o limite atual de escrita não muda).
    /// </summary>
    public RamOptimizationPlan PrepareOptimization()
    {
        ThrowIfDisposed();
        _ = RamProfiles.GetPolicy(SelectedProfile);
        if (StateReadOnly)
            throw new InvalidOperationException("O estado está somente leitura (arquivo em uso ou corrompido); nada será aplicado.");
        if (OperationBusy)
            throw new InvalidOperationException("Já existe uma operação em andamento.");

        var items = _startupItems.Select(item => Categorize(item, SelectedProfile)).ToList();
        return new RamOptimizationPlan(
            SelectedProfile,
            RecommendedProfile is { } recommended && recommended != SelectedProfile,
            Metrics,
            items);
    }

    private static RamOptimizationPlanItem Categorize(RamStartupItem item, RamProfileKind profile)
    {
        if (item.Identity.SourceKind != RamStartupSourceKind.CurrentUserRun)
            return new(item, RamOptimizationCategory.C,
                "Fora do limite atual de escrita (só HKCU Run é gravável neste fluxo) — somente leitura");
        if (!item.Eligible || item.Status != RamStartupItemStatus.Manageable)
            return new(item, RamOptimizationCategory.C,
                item.IneligibilityReason ?? "Não gerenciável para alteração individual");

        return profile switch
        {
            RamProfileKind.Essential4 => new(item, RamOptimizationCategory.A,
                "Essencial: revisão ampla de item gerenciável (você viu o escopo antes de aplicar)"),
            RamProfileKind.Performance16 => new(item, RamOptimizationCategory.B,
                "Desempenho: nenhuma desativação automática — só com confirmação específica"),
            _ => item.WorkingSetBytes is > 0
                ? new(item, RamOptimizationCategory.A, "Equilibrado: consumo medido nesta amostra")
                : new(item, RamOptimizationCategory.B, "Equilibrado: sem consumo medido nesta amostra — exige confirmação específica"),
        };
    }

    /// <summary>
    /// Executa o plano item a item pelo serviço jornalizado (backup+diário confirmados antes de
    /// cada escrita, item revalidado na hora). Categoria B só roda com
    /// <paramref name="includeCategoryB"/>; C nunca roda. Segunda chamada concorrente volta
    /// <see cref="RamOptimizationResult.Busy"/> sem tocar em nada.
    /// </summary>
    public async Task<RamOptimizationResult> ExecuteOptimizationAsync(
        RamOptimizationPlan plan,
        bool includeCategoryB,
        CancellationToken cancellationToken = default,
        Action<string>? progress = null)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(plan);
        if (Interlocked.Exchange(ref _operationBusy, 1) != 0)
        {
            return new RamOptimizationResult(
                Array.Empty<string>(), Array.Empty<RamOptimizationItemOutcome>(), Array.Empty<RamOptimizationItemOutcome>(),
                Cancelled: false, Busy: true, RestartRequired: false,
                plan.MetricsBefore, Metrics,
                "Já existe uma otimização ou operação em andamento.");
        }

        try
        {
            var core = await Task.Run(
                () => ExecuteOptimizationCore(plan, includeCategoryB, cancellationToken, progress),
                CancellationToken.None);
            CurrentPreview = null;
            LoadState();
            if (IsActive)
            {
                await RefreshStartupAsync();
                await RefreshMetricsAsync();
            }
            var result = core with
            {
                RestartRequired = core.Applied.Count > 0 && State.RestartPending,
                MetricsAfter = Metrics,
                Message = State.RestartPending && core.Applied.Count > 0
                    ? core.Message + " As alterações valem no próximo logon ou reinicialização."
                    : core.Message,
            };
            LastOperationMessage = result.Message;
            return result;
        }
        finally { Interlocked.Exchange(ref _operationBusy, 0); }
    }

    private RamOptimizationResult ExecuteOptimizationCore(
        RamOptimizationPlan plan, bool includeCategoryB, CancellationToken cancellationToken, Action<string>? progress)
    {
        var applied = new List<string>();
        var failed = new List<RamOptimizationItemOutcome>();
        var skipped = new List<RamOptimizationItemOutcome>();
        bool cancelled = false;
        int total = plan.Items.Count(i => i.Category != RamOptimizationCategory.C);
        int done = 0;

        // Progresso é só observação: uma exceção do chamador (ex.: janela fechando) nunca pode
        // abortar o lote nem deixar o estado em memória atrás do diário já gravado.
        void Report(string message)
        {
            try { progress?.Invoke(message); } catch { }
        }

        foreach (var entry in plan.Items)
        {
            string name = entry.Item.DisplayName;
            if (entry.Category == RamOptimizationCategory.C)
            {
                skipped.Add(new(name, entry.Category, entry.Reason));
                continue;
            }
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                skipped.Add(new(name, entry.Category, "Cancelado antes da execução"));
                done++;
                continue;
            }
            if (entry.Category == RamOptimizationCategory.B && !includeCategoryB)
            {
                skipped.Add(new(name, entry.Category, "Categoria B não confirmada especificamente — não executada"));
                done++;
                continue;
            }

            Report($"Aplicando ({done + 1}/{total}): {name}…");
            RamStartupPreview preview;
            try { preview = _startupService.CreatePreview(entry.Item, plan.Profile); }
            catch (Exception ex)
            {
                failed.Add(new(name, entry.Category, "Pré-verificação: " + ex.Message));
                done++;
                continue;
            }

            var result = _startupService.Disable(preview, confirmed: true);
            switch (result.Kind)
            {
                case RamStartupOperationResultKind.Applied:
                    applied.Add(name);
                    break;
                case RamStartupOperationResultKind.Uncertain:
                    failed.Add(new(name, entry.Category, result.Message));
                    break;
                case RamStartupOperationResultKind.ExternalConflict:
                case RamStartupOperationResultKind.ReadOnly:
                    skipped.Add(new(name, entry.Category, result.Message));
                    break;
                default:
                    failed.Add(new(name, entry.Category, result.Message));
                    break;
            }
            done++;
            Report($"Aplicadas {applied.Count} de {total}…");
        }

        // "Aplicado 0" nunca pode parecer sucesso silencioso: diz o motivo exato — B não
        // confirmada, cancelamento ou nenhum item habilitado.
        string message;
        if (applied.Count == 0 && failed.Count == 0)
        {
            if (cancelled)
                message = "Nada foi aplicado (aplicação cancelada).";
            else if (total == 0)
                message = "Nenhuma otimização segura disponível no momento para este perfil — " +
                          "nenhum item executável está habilitado agora.";
            else if (skipped.Any(s => s.Category == RamOptimizationCategory.B))
                message = "Nada foi aplicado: os itens executáveis eram de categoria B e não foram confirmados.";
            else
                message = "Nada foi aplicado.";
        }
        else
        {
            message = cancelled
                ? $"Aplicação cancelada: {applied.Count} aplicada(s), {failed.Count} falha(s), {skipped.Count} ignorada(s)."
                : $"Otimização concluída: {applied.Count} aplicada(s), {failed.Count} falha(s), {skipped.Count} ignorada(s).";
            if (applied.Count == 0)
                message = "Nada foi aplicado. " + message;
        }
        return new RamOptimizationResult(applied, failed, skipped, cancelled, Busy: false,
            RestartRequired: false, plan.MetricsBefore, null, message);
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
            // Um erro antigo (WMI pontual, falha de uma operação) não pode ficar na barra de
            // status para sempre: a leitura nova deu certo, então ele deixou de ser verdade.
            Error = null;
            // Com uma operação em andamento nesta instância, o journal InProgress é dela —
            // reconciliar aqui (reentrada na página) fecharia o item em voo como interrompido.
            // A reconciliação acontece na próxima entrada com o controller ocioso.
            string? reconciled = OperationBusy ? null : ReconcileInterruptedOperation();
            if (State.SelectedProfile is { } profile) SelectedProfile = RamProfiles.SelectManually(profile);
            Notice = reconciled ?? (loaded.Status == RamStateLoadStatus.Recovered
                ? string.Join(" · ", loaded.Messages)
                : null);
        }
        else
        {
            State = RamOptimizerState.CreateNew(_clock.UtcNow);
            StateReadOnly = true;
            if (loaded.Status == RamStateLoadStatus.Unavailable)
            {
                // Arquivo em uso não é corrupção: não grava por cima do estado existente, mas
                // também não acusa defeito nem bloqueia o arquivo no disco.
                Notice = string.Join(" · ", loaded.Messages);
                Error = null;
            }
            else
            {
                Error = string.Join(" · ", loaded.Messages);
            }
        }
    }

    /// <summary>
    /// Fecha o diário de uma operação que ficou "em andamento" (app fechado ou queda no meio).
    /// Sem isso, ela nunca é mostrada e as próximas tentativas são recusadas com a mensagem
    /// "existe uma operação anterior pendente de revisão" — sem nada para revisar.
    /// </summary>
    private string? ReconcileInterruptedOperation()
    {
        if (State.ActiveOperation is not { Status: RamOperationStatus.InProgress } pending) return null;

        const string reason = "A operação foi interrompida antes de terminar (o aplicativo foi fechado).";
        pending.Status = RamOperationStatus.Uncertain;
        pending.CompletedAtUtc = _clock.UtcNow;
        pending.Error = reason;

        // Os itens do diário viram alterações incertas restauráveis. Sem promover para Changes,
        // um Disable interrompido depois da escrita no registro ficava sem caminho de volta pela
        // interface: o snapshot só existia no histórico. Restaurar a partir daqui é seguro porque
        // o Restore compara o valor atual com Original/Applied antes de escrever qualquer coisa.
        foreach (var item in pending.Items)
        {
            item.Status = RamChangeStatus.Uncertain;
            item.Error = reason;
            State.Changes.RemoveAll(c =>
                string.Equals(c.Id, item.Id, StringComparison.OrdinalIgnoreCase) ||
                (c.Identity != null && item.Identity != null &&
                 string.Equals(c.Identity.Id, item.Identity.Id, StringComparison.OrdinalIgnoreCase)));
            State.Changes.Add(item);
        }

        State.ActiveOperation = null;
        State.Status = RamOptimizerStatus.Error;
        State.LastError = reason;
        RamOptimizerStartupService.AddHistory(State, pending);
        try { _store.Save(State); }
        catch (Exception ex) { return reason + " O aviso não pôde ser gravado: " + ex.Message; }
        return reason + " Confira as entradas de inicialização antes de tentar de novo.";
    }

    private bool ShouldApply(int generation) => IsActive && !_disposed && generation == _generation;

    /// <summary>
    /// Cruza cada item de inicialização com os processos **desta amostra**: soma o working set
    /// dos processos cujo executável casa com o comando da entrada (ou cujo nome casa com a
    /// entrada). Sem isto, todo item nascia sem consumo e o perfil Equilibrado nunca tinha
    /// categoria A em produção — só nos testes, onde o fake injetava o valor à mão.
    /// </summary>
    private void EnrichStartupWorkingSets()
    {
        if (_startupItems.Count == 0 || Processes.Count == 0) return;

        var byPath = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Processes)
        {
            if (p.WorkingSetBytes is not { } bytes || bytes == 0) continue;
            if (!string.IsNullOrWhiteSpace(p.ExecutablePath))
                byPath[p.ExecutablePath!] = byPath.GetValueOrDefault(p.ExecutablePath!) + bytes;
            if (!string.IsNullOrWhiteSpace(p.ProcessName))
                byName[p.ProcessName] = byName.GetValueOrDefault(p.ProcessName) + bytes;
        }
        if (byPath.Count == 0 && byName.Count == 0) return;

        foreach (var item in _startupItems)
        {
            ulong? measured = null;
            if (StartupManager.ExeFromCommand(item.Command) is { Length: > 0 } exe &&
                byPath.TryGetValue(exe, out ulong byExe))
                measured = byExe;
            else if (byName.TryGetValue(item.DisplayName, out ulong byProcName))
                measured = byProcName;
            else if (!string.IsNullOrWhiteSpace(item.DisplayName) &&
                     Path.GetFileNameWithoutExtension(item.DisplayName) is { Length: > 0 } stem &&
                     byName.TryGetValue(stem, out ulong byStem))
                measured = byStem;

            if (measured is > 0) item.WorkingSetBytes = measured;
        }
    }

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
