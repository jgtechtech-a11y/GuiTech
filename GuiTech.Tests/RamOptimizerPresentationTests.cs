using System.IO;
using System.Xml.Linq;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class RamOptimizerPresentationTests
{
    private const ulong GiB = RamMetricsCalculator.BytesPerGiB;
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Entrar_apresenta_metricas_e_recomendacao_sem_otimizar()
    {
        var context = new PresentationContext();

        await context.Controller.EnterAsync();

        Assert.Equal(RamProfileKind.Balanced8, context.Controller.RecommendedProfile);
        Assert.Equal(RamProfileKind.Balanced8, context.Controller.SelectedProfile);
        Assert.Equal(8UL * GiB, context.Controller.Metrics!.InstalledBytes);
        Assert.Equal(0, context.Registry.WriteAttempts);
        Assert.Equal(0, context.Store.SaveCount);
    }

    [Fact]
    public async Task Selecao_manual_persiste_e_prevalece_em_novo_controlador()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();

        context.Controller.SelectProfile(RamProfileKind.Performance16);
        var second = context.CreateController();
        await second.EnterAsync();

        Assert.Equal(RamProfileKind.Performance16, second.SelectedProfile);
        Assert.Equal(RamProfileKind.Balanced8, second.RecommendedProfile);
        Assert.Equal(RamProfileKind.Performance16, context.Store.State!.SelectedProfile);
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Persistencia_real_json_recupera_selecao_em_nova_instancia()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("ram-ui.json"), new RamOptimizerTestClock());
        var context = new PresentationContext(store);
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var second = new PresentationContext(store);
        await second.Controller.EnterAsync();

        Assert.Equal(RamProfileKind.Essential4, second.Controller.SelectedProfile);
        Assert.Equal(0, context.Registry.WriteAttempts);
        Assert.Equal(0, second.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Perfil_invalido_e_recusado_sem_escrita()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();

        Assert.Throws<ArgumentOutOfRangeException>(() => context.Controller.SelectProfile((RamProfileKind)999));
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Metricas_indisponiveis_nao_viram_zero_nem_recomendacao()
    {
        var context = new PresentationContext();
        context.Memory.Handler = () => new RamMetricsSnapshot { CapturedAtUtc = Now };

        await context.Controller.EnterAsync();

        Assert.Null(context.Controller.Metrics!.InstalledBytes);
        Assert.Null(context.Controller.Metrics.InUseBytes);
        Assert.Null(context.Controller.Metrics.UtilizationPercent);
        Assert.Null(context.Controller.Metrics.ProcessCount);
        Assert.Null(context.Controller.RecommendedProfile);
    }

    [Fact]
    public async Task Processos_ordenam_por_working_set_com_indisponivel_no_final()
    {
        var context = new PresentationContext();
        context.Processes.Handler = () => new[]
        {
            new RamProcessMemoryInfo { ProcessId = 1, ProcessName = "cem", WorkingSetBytes = 100 },
            new RamProcessMemoryInfo { ProcessId = 2, ProcessName = "desconhecido", WorkingSetBytes = null },
            new RamProcessMemoryInfo { ProcessId = 3, ProcessName = "trezentos", WorkingSetBytes = 300 },
        };
        await context.Controller.EnterAsync();

        Assert.Equal(new[] { 3, 1, 2 }, context.Controller.Processes.Select(p => p.ProcessId).ToArray());
        context.Controller.SetProcessSort(false);
        Assert.Equal(new[] { 1, 3, 2 }, context.Controller.Processes.Select(p => p.ProcessId).ToArray());
    }

    [Fact]
    public async Task Falha_de_processos_nao_derruba_a_pagina()
    {
        var context = new PresentationContext();
        context.Processes.Handler = () => throw new UnauthorizedAccessException("negado");

        await context.Controller.EnterAsync();

        Assert.Empty(context.Controller.Processes);
        Assert.Contains("processos", context.Controller.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Apresentacao_de_processo_trata_caminho_e_working_set_indisponiveis()
    {
        var display = new RamProcessDisplay(new RamProcessMemoryInfo
        {
            ProcessId = 10,
            ProcessName = "protegido",
            WorkingSetBytes = null,
            ExecutablePath = null,
        });

        Assert.Equal("Indisponível", display.WorkingSet);
        Assert.Equal("Caminho indisponível", display.Path);
        Assert.Equal(10, display.Pid);
    }

    [Fact]
    public void Inventario_e_agrupado_por_origem_sem_tornar_read_only_gerenciavel()
    {
        var items = new[]
        {
            ManageableItem("run", RamStartupSourceKind.CurrentUserRun),
            ReadOnlyItem("runonce", RamStartupSourceKind.CurrentUserRunOnce),
            ReadOnlyItem("machine", RamStartupSourceKind.MachineRun),
            ReadOnlyItem("machineonce", RamStartupSourceKind.MachineRunOnce),
            ReadOnlyItem("userfolder", RamStartupSourceKind.CurrentUserStartupFolder),
            ReadOnlyItem("commonfolder", RamStartupSourceKind.CommonStartupFolder),
        };

        var groups = RamOptimizerPageController.BuildGroups(items, RamProfileKind.Essential4);

        Assert.Equal(6, groups.Count);
        Assert.Equal(new[] { "HKCU Run", "HKCU RunOnce", "HKLM Run", "HKLM RunOnce", "Startup do usuário", "Startup comum" }, groups.Select(g => g.Name).ToArray());
        Assert.DoesNotContain(groups.Skip(1).SelectMany(g => g.Items), i => i.Eligible);
    }

    [Fact]
    public async Task Selecionar_item_e_abrir_preview_nao_escreve_nem_salva()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();

        context.Controller.SelectStartupItem(context.StartupItem);
        var preview = context.Controller.CreateSelectedPreview();

        Assert.Same(context.StartupItem, context.Controller.SelectedStartupItem);
        Assert.Equal(context.StartupItem.DisplayName, preview.DisplayName);
        Assert.Equal(0, context.Registry.WriteAttempts);
        Assert.Equal(0, context.Store.SaveCount);
    }

    [Fact]
    public async Task Cancelar_confirmacao_nao_tem_efeitos()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        context.Controller.SelectStartupItem(context.StartupItem);
        context.Controller.CreateSelectedPreview();

        var result = await context.Controller.ConfirmPreviewAsync(false);

        Assert.Equal(RamStartupOperationResultKind.Cancelled, result.Kind);
        Assert.Equal(0, context.Registry.WriteAttempts);
        Assert.Equal(0, context.Store.SaveCount);
        Assert.Null(context.Controller.CurrentPreview);
    }

    [Fact]
    public async Task Confirmacao_explicita_desativa_e_atualiza_historico()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        context.Controller.SelectStartupItem(context.StartupItem);
        context.Controller.CreateSelectedPreview();

        var result = await context.Controller.ConfirmPreviewAsync(true);

        Assert.Equal(RamStartupOperationResultKind.Applied, result.Kind);
        Assert.Equal(1, context.Registry.WriteCount);
        Assert.Single(context.Controller.State.Changes);
        Assert.Single(context.Controller.History);
        Assert.Equal(RamOperationStatus.Succeeded, context.Controller.History[0].Status);
    }

    [Fact]
    public async Task Restauracao_individual_e_confirmada_pelo_controlador()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        context.Controller.SelectStartupItem(context.StartupItem);
        context.Controller.CreateSelectedPreview();
        var applied = await context.Controller.ConfirmPreviewAsync(true);

        var restored = await context.Controller.RestoreChangeAsync(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Restored, restored.Kind);
        Assert.Equal(2, context.Registry.WriteCount);
        Assert.Empty(context.Controller.State.Changes);
        Assert.Equal(RamOperationStatus.Restored, context.Controller.History[0].Status);
    }

    [Fact]
    public async Task Conflito_externo_e_exibido_sem_sobrescrever()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        context.Controller.SelectStartupItem(context.StartupItem);
        context.Controller.CreateSelectedPreview();
        var applied = await context.Controller.ConfirmPreviewAsync(true);
        context.Registry.Current = Enabled(0x06);

        var result = await context.Controller.RestoreChangeAsync(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.ExternalConflict, result.Kind);
        Assert.Equal(1, context.Registry.WriteCount);
        Assert.Equal(RamChangeStatus.ExternalConflict, context.Controller.State.Changes[0].Status);
        Assert.Equal(Enabled(0x06).DataBase64, context.Registry.Current.DataBase64);
    }

    [Fact]
    public async Task Estado_incerto_permanece_visivel_no_historico()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        context.Controller.SelectStartupItem(context.StartupItem);
        context.Controller.CreateSelectedPreview();
        context.Registry.ThrowAfterWrite = true;

        var result = await context.Controller.ConfirmPreviewAsync(true);

        Assert.Equal(RamStartupOperationResultKind.Uncertain, result.Kind);
        Assert.Equal(RamOperationStatus.Uncertain, context.Controller.History[0].Status);
        Assert.Equal(RamChangeStatus.Uncertain, context.Controller.State.Changes[0].Status);
        Assert.Equal("Estado incerto", new RamHistoryDisplay(context.Controller.History[0]).Result);
    }

    [Fact]
    public async Task Item_somente_leitura_nao_abre_preview_nem_escreve()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        var readOnly = ReadOnlyItem("machine", RamStartupSourceKind.MachineRun);
        context.Controller.SelectStartupItem(readOnly);

        Assert.Throws<InvalidOperationException>(() => context.Controller.CreateSelectedPreview());
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Sair_da_pagina_descarta_resultado_antigo_e_impede_novas_coletas()
    {
        var context = new PresentationContext();
        var delayed = new TaskCompletionSource<RamMetricsSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Memory.Handler = () => delayed.Task.GetAwaiter().GetResult();

        var entering = context.Controller.EnterAsync();
        context.Controller.Leave();
        delayed.SetResult(ValidMetrics(4));
        await entering;

        Assert.Null(context.Controller.Metrics);
        int calls = context.Memory.Calls;
        await context.Controller.RefreshAllAsync();
        Assert.Equal(calls, context.Memory.Calls);
        Assert.False(context.Controller.IsActive);
    }

    [Fact]
    public async Task Coletas_de_metricas_nao_se_sobrepoem()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        var delayed = new TaskCompletionSource<RamMetricsSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Memory.Handler = () => delayed.Task.GetAwaiter().GetResult();

        var first = context.Controller.RefreshMetricsAsync();
        for (int i = 0; i < 20 && context.Memory.Calls < 2; i++) await Task.Delay(5);
        var second = context.Controller.RefreshMetricsAsync();

        Assert.Equal(2, context.Memory.Calls);
        delayed.SetResult(ValidMetrics(16));
        await Task.WhenAll(first, second);
        Assert.Equal(2, context.Memory.Calls);
    }

    [Fact]
    public async Task Dispose_interrompe_o_ciclo_de_vida_das_coletas()
    {
        var context = new PresentationContext();
        await context.Controller.EnterAsync();
        int memoryCalls = context.Memory.Calls;
        int processCalls = context.Processes.Calls;
        int startupCalls = context.Startup.Calls;

        context.Controller.Leave();
        await context.Controller.RefreshAllAsync();
        context.Controller.Dispose();

        Assert.False(context.Controller.IsActive);
        Assert.Equal(memoryCalls, context.Memory.Calls);
        Assert.Equal(processCalls, context.Processes.Calls);
        Assert.Equal(startupCalls, context.Startup.Calls);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => context.Controller.EnterAsync());
    }

    [Fact]
    public async Task Estado_corrompido_impede_persistir_perfil_sem_tocar_no_windows()
    {
        var context = new PresentationContext();
        context.Store.Corrupt = true;
        await context.Controller.EnterAsync();

        Assert.True(context.Controller.StateReadOnly);
        Assert.Throws<InvalidOperationException>(() => context.Controller.SelectProfile(RamProfileKind.Essential4));
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public void Xaml_integra_pagina_com_recursos_dinamicos_e_nomes_acessiveis()
    {
        var document = XDocument.Load(ProjectFile("MainWindow.xaml"));
        var nameAttribute = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        var page = document.Descendants().Single(e => e.Attribute(nameAttribute)?.Value == "PageRamOptimizer");
        var navigation = document.Descendants().Single(e => e.Attribute(nameAttribute)?.Value == "NavRamOptimizer");

        Assert.Equal("PageRamOptimizer", navigation.Attribute("Tag")?.Value);
        Assert.True(page.ToString().Split("DynamicResource", StringSplitOptions.None).Length > 20);
        Assert.True(page.Descendants().Attributes().Count(a => a.Name.LocalName == "AutomationProperties.Name") >= 6);
        Assert.DoesNotContain("#", page.ToString()); // sem cor fixa fora dos dois temas
    }

    [Fact]
    public void Navegacao_existente_inclui_ram_optimizer_e_finaliza_coletas_ao_sair()
    {
        string code = File.ReadAllText(ProjectFile("MainWindow.xaml.cs"));

        Assert.Contains("case \"PageRamOptimizer\": EnterRamOptimizerPage(); break;", code, StringComparison.Ordinal);
        Assert.Contains("if (PageRamOptimizer.IsVisible && name != \"PageRamOptimizer\") LeaveRamOptimizerPage();", code, StringComparison.Ordinal);
        Assert.Contains("ShutdownRamOptimizer();", code, StringComparison.Ordinal);
    }

    private static string ProjectFile(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = System.IO.Path.Combine(directory.FullName, name);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new FileNotFoundException($"Arquivo do projeto não encontrado: {name}");
    }

    // ------------------------------ Fakes

    private sealed class PresentationContext
    {
        public PresentationContext(IRamStateStore? store = null)
        {
            StartupItem = ManageableItem("App", RamStartupSourceKind.CurrentUserRun);
            Memory = new FakeMemory { Handler = () => ValidMetrics(8) };
            Processes = new FakeProcesses { Handler = () => Array.Empty<RamProcessMemoryInfo>() };
            Startup = new FakeStartup { Handler = () => new[] { StartupItem } };
            Registry = new FakeRegistry { Current = Enabled() };
            Store = store as FakeStore ?? new FakeStore();
            RealStore = store;
            Controller = CreateController();
        }

        public FakeMemory Memory { get; }
        public FakeProcesses Processes { get; }
        public FakeStartup Startup { get; }
        public FakeRegistry Registry { get; }
        public FakeStore Store { get; }
        public IRamStateStore? RealStore { get; }
        public RamStartupItem StartupItem { get; }
        public RamOptimizerPageController Controller { get; private set; }

        public RamOptimizerPageController CreateController()
            => new(Memory, Processes, Startup, Registry, (IRamStateStore?)RealStore ?? Store, new RamOptimizerTestClock());
    }

    private static RamMetricsSnapshot ValidMetrics(ulong installedGiB) => new()
    {
        CapturedAtUtc = Now,
        InstalledBytes = installedGiB * GiB,
        InstalledSource = "fake",
        UsableBytes = installedGiB * GiB,
        AvailableBytes = 2UL * GiB,
        InUseBytes = installedGiB * GiB - 2UL * GiB,
        UtilizationPercent = installedGiB == 0 ? null : (installedGiB * GiB - 2UL * GiB) / (double)(installedGiB * GiB) * 100,
        CommittedBytes = 3UL * GiB,
        CommitLimitBytes = 16UL * GiB,
        ProcessCount = 100,
    };

    private static RamStartupItem ManageableItem(string name, RamStartupSourceKind kind)
    {
        var identity = RamStartupIdentityRules.CreateRun(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default,
            RamStartupSourceKind.CurrentUserRun, RamStartupIdentityRules.RunPath,
            RamStartupIdentityRules.ApprovedRunPath, name, "String", @"C:\Apps\app.exe");
        return new RamStartupItem
        {
            Identity = identity,
            DisplayName = name,
            Detail = "Registro · usuário · Run",
            Command = @"C:\Apps\app.exe",
            Status = RamStartupItemStatus.Manageable,
            EnableState = RamStartupEnableState.Enabled,
            Eligible = true,
            ApprovalSnapshot = Enabled(),
        };
    }

    private static RamStartupItem ReadOnlyItem(string name, RamStartupSourceKind kind)
    {
        var identity = RamStartupIdentityRules.CreateRun(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry64,
            kind is RamStartupSourceKind.MachineRunOnce ? RamStartupSourceKind.MachineRunOnce : RamStartupSourceKind.MachineRun,
            RamStartupIdentityRules.RunPath, RamStartupIdentityRules.ApprovedRunPath,
            name, "String", @"C:\Apps\machine.exe");
        if (kind is RamStartupSourceKind.CurrentUserRunOnce or RamStartupSourceKind.CurrentUserStartupFolder or RamStartupSourceKind.CommonStartupFolder)
        {
            identity.SourceKind = kind;
            identity.Approval.Hive = RamRegistryHiveKind.CurrentUser;
            identity.Approval.View = RamRegistryViewKind.Default;
        }
        return new RamStartupItem
        {
            Identity = identity,
            DisplayName = name,
            Detail = kind.ToString(),
            Command = @"C:\Apps\machine.exe",
            Status = RamStartupItemStatus.ReadOnly,
            EnableState = RamStartupEnableState.Enabled,
            Eligible = false,
            ApprovalSnapshot = Enabled(),
        };
    }

    private static RamRegistrySnapshot Enabled(byte prefix = 0x02)
    {
        var data = new byte[12];
        data[0] = prefix;
        return new RamRegistrySnapshot
        {
            KeyExisted = true, ValueExisted = true, Kind = "Binary", DataBase64 = Convert.ToBase64String(data),
        };
    }

    private sealed class FakeMemory : IRamMemorySource
    {
        public required Func<RamMetricsSnapshot> Handler { get; set; }
        public int Calls { get; private set; }
        public RamMetricsSnapshot Read() { Calls++; return Handler(); }
    }

    private sealed class FakeProcesses : IRamProcessInventory
    {
        public required Func<IReadOnlyList<RamProcessMemoryInfo>> Handler { get; set; }
        public int Calls { get; private set; }
        public IReadOnlyList<RamProcessMemoryInfo> ReadTop(int maximumCount) { Calls++; return Handler(); }
    }

    private sealed class FakeStartup : IRamStartupInventory
    {
        public required Func<IReadOnlyList<RamStartupItem>> Handler { get; set; }
        public int Calls { get; private set; }
        public IReadOnlyList<RamStartupItem> List() { Calls++; return Handler(); }
    }

    private sealed class FakeRegistry : IRamRegistry
    {
        private bool _throwNextRead;
        public RamRegistrySnapshot Current { get; set; } = new();
        public int WriteCount { get; private set; }
        public int DeleteValueCount { get; private set; }
        public int DeleteKeyCount { get; private set; }
        public int WriteAttempts => WriteCount + DeleteValueCount + DeleteKeyCount;
        public bool ThrowAfterWrite { get; set; }

        public IReadOnlyList<RamRegistryValueInfo> ReadValues(RamRegistryHiveKind hive, RamRegistryViewKind view, string keyPath)
            => Array.Empty<RamRegistryValueInfo>();

        public RamRegistrySnapshot Read(RamRegistryLocation location)
        {
            if (_throwNextRead)
            {
                _throwNextRead = false;
                throw new IOException("falha posterior simulada");
            }
            return RamStartupBinaryFormat.Clone(Current);
        }

        public void WriteBinary(RamRegistryLocation location, byte[] data)
        {
            WriteCount++;
            if (!RamStartupIdentityRules.IsWritableApproval(location)) throw new UnauthorizedAccessException();
            Current = new RamRegistrySnapshot
            {
                KeyExisted = true, ValueExisted = true, Kind = "Binary", DataBase64 = Convert.ToBase64String(data),
            };
            if (ThrowAfterWrite) _throwNextRead = true;
        }

        public void DeleteValue(RamRegistryLocation location)
        {
            DeleteValueCount++;
            Current = new RamRegistrySnapshot { KeyExisted = true, ValueExisted = false };
        }

        public void DeleteKeyIfEmpty(RamRegistryLocation location)
        {
            DeleteKeyCount++;
            Current = new RamRegistrySnapshot { KeyExisted = false, ValueExisted = false };
        }
    }

    private sealed class FakeStore : IRamStateStore
    {
        public RamOptimizerState? State { get; private set; }
        public int SaveCount { get; private set; }
        public bool Corrupt { get; set; }

        public RamStateLoadResult Load()
        {
            if (Corrupt) return new(RamStateLoadStatus.Corrupt, null, new[] { "corrupção simulada" });
            return State == null
                ? new(RamStateLoadStatus.New, RamOptimizerState.CreateNew(Now), Array.Empty<string>())
                : new(RamStateLoadStatus.Loaded, State, Array.Empty<string>());
        }

        public void Save(RamOptimizerState state)
        {
            SaveCount++;
            state.UpdatedAtUtc = Now;
            var errors = RamOptimizerStateValidator.Validate(state);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" · ", errors));
            State = state;
        }
    }
}
