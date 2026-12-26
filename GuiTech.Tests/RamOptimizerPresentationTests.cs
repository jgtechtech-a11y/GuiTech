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

    [Fact]
    public async Task Operacao_interrompida_e_fechada_no_historico_ao_abrir()
    {
        using var temp = new RamOptimizerTestDirectory();
        var clock = new RamOptimizerTestClock();
        var store = new RamJsonStateStore(temp.Path("ram-ui.json"), clock);
        var state = RamOptimizerState.CreateNew(clock.UtcNow);
        state.SelectedProfile = RamProfileKind.Balanced8;
        state.ActiveOperation = new RamOperationRecord
        {
            OperationId = "operacao-interrompida",
            Kind = RamOperationKind.ApplyProfile,
            Status = RamOperationStatus.InProgress,
            Profile = RamProfileKind.Balanced8,
            StartedAtUtc = clock.UtcNow,
            Items = new List<RamStartupChange>(),
        };
        store.Save(state);

        // Nova entrada na página = aplicativo reaberto depois de cair no meio da operação.
        var context = new PresentationContext(store);
        await context.Controller.EnterAsync();

        Assert.Null(context.Controller.State.ActiveOperation);
        var history = context.Controller.History.Single(o => o.OperationId == "operacao-interrompida");
        Assert.Equal(RamOperationStatus.Uncertain, history.Status);
        Assert.Contains("interrompida", context.Controller.Notice ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, context.Registry.WriteAttempts);

        // O diário corrigido já foi persistido: reabrir de novo não repete o aviso.
        var second = new PresentationContext(store);
        await second.Controller.EnterAsync();
        Assert.Null(second.Controller.State.ActiveOperation);
        Assert.DoesNotContain("interrompida", second.Controller.Notice ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Disable_interrompido_apos_a_escrita_vira_alteracao_restauravel()
    {
        using var temp = new RamOptimizerTestDirectory();
        var clock = new RamOptimizerTestClock();
        var store = new RamJsonStateStore(temp.Path("ram-ui.json"), clock);

        // Diário como ficaria se o processo morresse depois de escrever no registro, mas antes
        // de promover a alteração para Changes: InProgress, item aplicado e Changes vazio.
        var identity = ManageableItem("App", RamStartupSourceKind.CurrentUserRun).Identity;
        var original = Enabled();
        var applied = RamStartupBinaryFormat.CreateDisabled(clock.UtcNow);
        var change = new RamStartupChange
        {
            Id = "mudanca-crash",
            OperationId = "op-crash",
            Profile = RamProfileKind.Essential4,
            Status = RamChangeStatus.Applied,
            Identity = identity,
            Original = original,
            Applied = applied,
        };
        var state = RamOptimizerState.CreateNew(clock.UtcNow);
        state.SelectedProfile = RamProfileKind.Essential4;
        state.ActiveOperation = new RamOperationRecord
        {
            OperationId = "op-crash",
            Kind = RamOperationKind.ApplyProfile,
            Status = RamOperationStatus.InProgress,
            Profile = RamProfileKind.Essential4,
            StartedAtUtc = clock.UtcNow,
            Items = new List<RamStartupChange> { change },
        };
        store.Save(state);

        // Reabrir o app: o registro já está com o valor desativado aplicado.
        var context = new PresentationContext(store);
        context.Registry.Current = RamStartupBinaryFormat.Clone(applied);
        await context.Controller.EnterAsync();

        Assert.Null(context.Controller.State.ActiveOperation);
        var promoted = Assert.Single(context.Controller.State.Changes);
        Assert.Equal("mudanca-crash", promoted.Id);
        Assert.Equal(RamChangeStatus.Uncertain, promoted.Status);
        Assert.Equal(0, context.Registry.WriteAttempts); // reconciliar nunca escreve no registro

        // Entrar de novo não duplica a alteração promovida.
        var second = new PresentationContext(store);
        second.Registry.Current = RamStartupBinaryFormat.Clone(applied);
        await second.Controller.EnterAsync();
        Assert.Single(second.Controller.State.Changes);

        // E a restauração pela interface volta o valor original.
        var restored = await second.Controller.RestoreChangeAsync("mudanca-crash", true);
        Assert.Equal(RamStartupOperationResultKind.Restored, restored.Kind);
        Assert.Equal(original.DataBase64, second.Registry.Current.DataBase64);
        Assert.Empty(second.Controller.State.Changes);
    }

    // ------------------------------ Fluxo APLICAR OTIMIZAÇÃO (D11)

    private static RamStartupItem MeasuredItem(string name, ulong? workingSetBytes = 300UL * 1024 * 1024)
    {
        var item = ManageableItem(name, RamStartupSourceKind.CurrentUserRun);
        item.WorkingSetBytes = workingSetBytes;
        return item;
    }

    private static PresentationContext OptimizationContext(params RamStartupItem[] items)
    {
        var context = new PresentationContext();
        context.Startup.Handler = () => items;
        context.Registry.ByValueName = items.ToDictionary(
            i => i.Identity.Source!.ValueName!, _ => Enabled(), StringComparer.OrdinalIgnoreCase);
        return context;
    }

    private static RamOptimizationPlanItem PlanItem(RamOptimizationPlan plan, string name)
        => plan.Items.Single(i => i.Item.DisplayName == name);

    [Fact]
    public async Task Equilibrado_usa_consumo_medido_dos_processos_sem_injecao_manual()
    {
        // Regressão de produção: o inventário não preenchia WorkingSetBytes dos itens, então
        // no Equilibrado tudo era B. Aqui o valor vem só do cruzamento com os processos fake.
        var medido = ManageableItem("medido-por-processo", RamStartupSourceKind.CurrentUserRun);
        var semProcesso = ManageableItem("sem-processo-rodando", RamStartupSourceKind.CurrentUserRun);
        semProcesso.Command = @"C:\Apps\outro.exe";
        var context = OptimizationContext(medido, semProcesso);
        context.Processes.Handler = () => new[]
        {
            new RamProcessMemoryInfo { ProcessId = 11, ProcessName = "app", ExecutablePath = @"C:\Apps\app.exe", WorkingSetBytes = 250UL * 1024 * 1024 },
        };
        await context.Controller.EnterAsync(); // Balanced8; refresh de processos roda no Enter

        var plan = context.Controller.PrepareOptimization();

        Assert.Equal(RamOptimizationCategory.A, PlanItem(plan, "medido-por-processo").Category);
        Assert.Equal(RamOptimizationCategory.B, PlanItem(plan, "sem-processo-rodando").Category);
    }

    [Fact]
    public async Task Nada_aplicado_e_dito_explicitamente_quando_B_nao_e_confirmada()
    {
        var context = OptimizationContext(MeasuredItem("b", workingSetBytes: null));
        await context.Controller.EnterAsync(); // Balanced8: filho único é B
        context.Controller.SelectProfile(RamProfileKind.Performance16);

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);

        Assert.Empty(result.Applied);
        Assert.Contains("Nada foi aplicado", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("categoria B", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Todos_os_itens_desativados_resultam_em_nada_aplicado_sem_dialogo_no_controller()
    {
        var disabled = ManageableItem("desativado", RamStartupSourceKind.CurrentUserRun);
        disabled.Status = RamStartupItemStatus.AlreadyDisabled;
        disabled.Eligible = false;
        disabled.IneligibilityReason = "A entrada já está desativada.";
        var active = ManageableItem("ativo", RamStartupSourceKind.CurrentUserRun);
        var context = OptimizationContext(disabled, active);
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Performance16);

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: false);

        Assert.Equal(1, plan.ExecutableCount); // só o "ativo" (B); o desativado é C
        Assert.Equal(RamOptimizationCategory.C, PlanItem(plan, "desativado").Category);
        Assert.Empty(result.Applied);
        Assert.Contains(result.Skipped, s => s.DisplayName == "desativado" && s.Category == RamOptimizationCategory.C);
        Assert.Contains("Nada foi aplicado", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Essencial_classifica_gerenciaveis_como_A()
    {
        var context = OptimizationContext(MeasuredItem("leve"), MeasuredItem("sem-medicao", workingSetBytes: null));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var plan = context.Controller.PrepareOptimization();

        Assert.Equal(RamOptimizationCategory.A, PlanItem(plan, "leve").Category);
        Assert.Equal(RamOptimizationCategory.A, PlanItem(plan, "sem-medicao").Category);
        Assert.Equal(0, plan.CountB);
    }

    [Fact]
    public async Task Equilibrado_so_classifica_A_quem_tem_consumo_medido()
    {
        var context = OptimizationContext(MeasuredItem("medido"), MeasuredItem("nao-medido", workingSetBytes: null));
        await context.Controller.EnterAsync(); // 8 GiB fake => recomendado Balanced8

        var plan = context.Controller.PrepareOptimization();

        Assert.Equal(RamProfileKind.Balanced8, plan.Profile);
        Assert.Equal(RamOptimizationCategory.A, PlanItem(plan, "medido").Category);
        Assert.Equal(RamOptimizationCategory.B, PlanItem(plan, "nao-medido").Category);
    }

    [Fact]
    public async Task Desempenho_nao_tem_categoria_A()
    {
        var context = OptimizationContext(MeasuredItem("jogo"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Performance16);

        var plan = context.Controller.PrepareOptimization();

        Assert.Equal(0, plan.CountA);
        Assert.Equal(RamOptimizationCategory.B, PlanItem(plan, "jogo").Category);
    }

    [Fact]
    public async Task Perfil_selecionado_diferente_do_recomendado_e_respeitado()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        Assert.Equal(RamProfileKind.Balanced8, context.Controller.RecommendedProfile);
        context.Controller.SelectProfile(RamProfileKind.Performance16);

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: false);

        Assert.True(plan.SelectedDiffersFromRecommended);
        Assert.Equal(RamProfileKind.Performance16, plan.Profile);
        Assert.Equal(RamProfileKind.Performance16, context.Controller.SelectedProfile);
        Assert.Equal(RamProfileKind.Performance16, context.Store.State!.SelectedProfile);
        Assert.Empty(result.Applied); // B não confirmada: nada aplicado, escolha mantida
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Sem_itens_elegiveis_informa_que_nao_ha_otimizacao_segura()
    {
        var context = OptimizationContext(ReadOnlyItem("so-leitura", RamStartupSourceKind.MachineRun));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);

        Assert.Equal(0, plan.ExecutableCount);
        Assert.Empty(result.Applied);
        Assert.Contains("Nenhuma otimização segura", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Categoria_A_executa_sem_confirmacao_especifica_e_B_nao()
    {
        var context = OptimizationContext(MeasuredItem("a-medido"), MeasuredItem("b-sem-medicao", workingSetBytes: null));
        await context.Controller.EnterAsync(); // Balanced8

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: false);

        Assert.Equal(new[] { "a-medido" }, result.Applied);
        Assert.Contains(result.Skipped, s => s.DisplayName == "b-sem-medicao" && s.Category == RamOptimizationCategory.B);
        Assert.Equal(Enabled().DataBase64, context.Registry.ByValueName!["b-sem-medicao"].DataBase64);
        Assert.NotEqual(Enabled().DataBase64, context.Registry.ByValueName!["a-medido"].DataBase64);
    }

    [Fact]
    public async Task Categoria_B_executa_com_confirmacao_especifica()
    {
        var context = OptimizationContext(MeasuredItem("a-medido"), MeasuredItem("b-sem-medicao", workingSetBytes: null));
        await context.Controller.EnterAsync();

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);

        Assert.Equal(2, result.Applied.Count);
        Assert.Contains("a-medido", result.Applied);
        Assert.Contains("b-sem-medicao", result.Applied);
        Assert.Equal(RamProfileKind.Balanced8, context.Controller.State.Changes[0].Profile);
    }

    [Fact]
    public async Task Item_proibido_nunca_e_executado()
    {
        var machine = ReadOnlyItem("maquina", RamStartupSourceKind.MachineRun);
        var context = OptimizationContext(machine, MeasuredItem("ok"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var plan = context.Controller.PrepareOptimization();
        Assert.Equal(RamOptimizationCategory.C, PlanItem(plan, "maquina").Category);

        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);

        Assert.Equal(new[] { "ok" }, result.Applied);
        Assert.Contains(result.Skipped, s => s.DisplayName == "maquina" && s.Category == RamOptimizationCategory.C);
        Assert.Equal(1, context.Registry.WriteCount); // só o item permitido escreveu
    }

    [Fact]
    public async Task Falha_no_backup_nao_escreve_nada()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        context.Store.FailAllSaves = true;

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);

        Assert.Empty(result.Applied);
        Assert.Contains(result.Failed, f => f.DisplayName == "app");
        Assert.Equal(0, context.Registry.WriteAttempts);
        Assert.Equal(Enabled().DataBase64, context.Registry.ByValueName!["app"].DataBase64);
    }

    [Fact]
    public async Task Falha_na_escrita_e_registrada_sem_aplicar()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        context.Registry.FailWritesFor.Add("app");

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);

        Assert.Empty(result.Applied);
        Assert.Contains(result.Failed, f => f.DisplayName == "app");
        Assert.Equal(Enabled().DataBase64, context.Registry.ByValueName!["app"].DataBase64);
    }

    [Fact]
    public async Task Conflito_externo_antes_da_execucao_pula_o_item_sem_escrever()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        context.Registry.ByValueName!["app"] = Enabled(0x06); // mudou depois da análise

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);

        Assert.Empty(result.Applied);
        Assert.Contains(result.Skipped, s => s.DisplayName == "app");
        Assert.Equal(0, context.Registry.WriteAttempts);
    }

    [Fact]
    public async Task Execucao_parcial_aplica_um_e_falha_outro()
    {
        var context = OptimizationContext(MeasuredItem("bom"), MeasuredItem("ruim"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        context.Registry.FailWritesFor.Add("ruim");

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: false);

        Assert.Equal(new[] { "bom" }, result.Applied);
        Assert.Contains(result.Failed, f => f.DisplayName == "ruim");
        Assert.Single(context.Controller.State.Changes);
    }

    [Fact]
    public async Task Cancelamento_no_meio_aplica_o_que_deu_e_pula_o_restante()
    {
        var context = OptimizationContext(MeasuredItem("primeiro"), MeasuredItem("segundo"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        using var cts = new CancellationTokenSource();
        int progressCalls = 0;

        var plan = context.Controller.PrepareOptimization();
        var result = await context.Controller.ExecuteOptimizationAsync(
            plan, includeCategoryB: false, cts.Token,
            _ => { if (++progressCalls == 1) cts.Cancel(); });

        Assert.True(result.Cancelled);
        Assert.Equal(new[] { "primeiro" }, result.Applied);
        Assert.Contains(result.Skipped, s => s.DisplayName == "segundo");
        Assert.Equal(Enabled().DataBase64, context.Registry.ByValueName!["segundo"].DataBase64);
    }

    [Fact]
    public async Task Dupla_execucao_simultanea_segunda_volta_ocupada()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        context.Registry.WriteHook = () => { entered.Set(); release.Wait(TimeSpan.FromSeconds(10)); };

        var plan = context.Controller.PrepareOptimization();
        var first = context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "a primeira execução deveria ter começado a escrever");
            var second = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: true);
            Assert.True(second.Busy);
            Assert.Empty(second.Applied);
        }
        finally { release.Set(); }

        var firstResult = await first;
        Assert.Equal(new[] { "app" }, firstResult.Applied);
        Assert.Equal(1, context.Registry.WriteCount);
    }

    [Fact]
    public async Task Metricas_indisponiveis_nao_impedem_a_aplicacao()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        context.Memory.Handler = () => throw new IOException("métricas indisponíveis (simulado)");
        await context.Controller.EnterAsync();
        Assert.Null(context.Controller.Metrics);
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var plan = context.Controller.PrepareOptimization();
        Assert.Null(plan.MetricsBefore);

        var result = await context.Controller.ExecuteOptimizationAsync(plan, includeCategoryB: false);
        Assert.Equal(new[] { "app" }, result.Applied);
        Assert.Null(result.MetricsBefore);
    }

    [Fact]
    public async Task Aplicacao_sinaliza_reinicializacao_pendente_sem_reiniciar()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);

        Assert.True(result.RestartRequired);
        Assert.True(context.Controller.State.RestartPending);
        Assert.Contains("próximo logon ou reinicialização", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Valores_antes_depois_e_metricas_no_resultado()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        string before = context.Registry.ByValueName!["app"].DataBase64!;

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);

        Assert.Equal(new[] { "app" }, result.Applied);
        Assert.NotEqual(before, context.Registry.ByValueName!["app"].DataBase64);
        Assert.NotNull(result.MetricsBefore);
        Assert.NotNull(result.MetricsAfter);
        Assert.Equal(result.MetricsBefore!.InstalledBytes, result.MetricsAfter!.InstalledBytes);
    }

    [Fact]
    public async Task Diario_persiste_e_alteracao_sobrevive_a_nova_instancia()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("ram-ui.json"), new RamOptimizerTestClock());
        var item = MeasuredItem("app");
        var context = new PresentationContext(store);
        context.Startup.Handler = () => new[] { item };
        context.Registry.ByValueName = new Dictionary<string, RamRegistrySnapshot>(StringComparer.OrdinalIgnoreCase)
            { ["app"] = Enabled() };
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);
        Assert.Equal(new[] { "app" }, result.Applied);
        string changeId = context.Controller.State.Changes[0].Id;

        var second = new PresentationContext(store);
        second.Startup.Handler = () => new[] { item };
        second.Registry.ByValueName = context.Registry.ByValueName;
        await second.Controller.EnterAsync();

        var persisted = Assert.Single(second.Controller.State.Changes);
        Assert.Equal(changeId, persisted.Id);
        Assert.Equal(RamChangeStatus.Applied, persisted.Status);
    }

    [Fact]
    public async Task Falha_na_persistencia_final_nao_declara_aplicado()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        // Save 1 = diário (antes da escrita); o próximo save é o resultado final.
        context.Store.FailOnSaveNumber = context.Store.SaveCount + 2;

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);

        Assert.Empty(result.Applied); // incerto não é sucesso
        Assert.Contains(result.Failed, f => f.DisplayName == "app");
    }

    [Fact]
    public async Task Restaurar_depois_de_aplicar_volta_o_original()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var applied = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);
        Assert.Equal(new[] { "app" }, applied.Applied);
        string changeId = context.Controller.State.Changes[0].Id;

        var restored = await context.Controller.RestoreChangeAsync(changeId, true);

        Assert.Equal(RamStartupOperationResultKind.Restored, restored.Kind);
        Assert.Equal(Enabled().DataBase64, context.Registry.ByValueName!["app"].DataBase64);
        Assert.Empty(context.Controller.State.Changes);
    }

    [Fact]
    public async Task Restaurar_com_conflito_externo_e_recusado_e_mantem_a_alteracao()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);
        string changeId = context.Controller.State.Changes[0].Id;
        context.Registry.ByValueName!["app"] = Enabled(0x06); // alguém mexeu depois

        var restored = await context.Controller.RestoreChangeAsync(changeId, true);

        Assert.Equal(RamStartupOperationResultKind.ExternalConflict, restored.Kind);
        Assert.Single(context.Controller.State.Changes);
        Assert.Equal(Enabled(0x06).DataBase64, context.Registry.ByValueName!["app"].DataBase64);
    }

    [Fact]
    public async Task Progresso_que_lanca_nao_aborta_a_aplicacao()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false,
            progress: _ => throw new InvalidOperationException("janela fechando (simulado)"));

        Assert.Equal(new[] { "app" }, result.Applied);
        Assert.Single(context.Controller.State.Changes);
    }

    [Fact]
    public async Task Zero_aplicados_nao_sinaliza_reinicializacao_nova()
    {
        var context = OptimizationContext(MeasuredItem("app"));
        await context.Controller.EnterAsync();
        context.Controller.SelectProfile(RamProfileKind.Essential4);
        context.Registry.FailWritesFor.Add("app");
        // Pendência antiga de outra sessão não pode ser atribuída a este lote vazio.
        context.Controller.State.RestartPending = true;

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false);

        Assert.Empty(result.Applied);
        Assert.False(result.RestartRequired);
    }

    [Fact]
    public async Task Cancelamento_com_restante_so_categoria_B_tambem_e_cancelamento()
    {
        var context = OptimizationContext(MeasuredItem("a"), MeasuredItem("b", workingSetBytes: null));
        await context.Controller.EnterAsync(); // Balanced8: a=A, b=B
        using var cts = new CancellationTokenSource();
        int calls = 0;

        var result = await context.Controller.ExecuteOptimizationAsync(
            context.Controller.PrepareOptimization(), includeCategoryB: false, cts.Token,
            _ => { if (++calls == 1) cts.Cancel(); });

        Assert.True(result.Cancelled);
        Assert.Equal(new[] { "a" }, result.Applied);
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

        // Modo por valor (fluxos com vários itens): cada nome de valor tem seu snapshot,
        // permitindo falha dirigida por item e escrita bloqueante para testes de concorrência.
        public Dictionary<string, RamRegistrySnapshot>? ByValueName { get; set; }
        public HashSet<string> FailWritesFor { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Action? WriteHook { get; set; }

        public IReadOnlyList<RamRegistryValueInfo> ReadValues(RamRegistryHiveKind hive, RamRegistryViewKind view, string keyPath)
            => Array.Empty<RamRegistryValueInfo>();

        public RamRegistrySnapshot Read(RamRegistryLocation location)
        {
            if (_throwNextRead)
            {
                _throwNextRead = false;
                throw new IOException("falha posterior simulada");
            }
            if (ByValueName != null && ByValueName.TryGetValue(location.ValueName, out var byName))
                return RamStartupBinaryFormat.Clone(byName);
            return RamStartupBinaryFormat.Clone(Current);
        }

        public void WriteBinary(RamRegistryLocation location, byte[] data)
        {
            WriteHook?.Invoke();
            if (FailWritesFor.Contains(location.ValueName))
                throw new IOException("escrita simulada falhou: " + location.ValueName);
            WriteCount++;
            if (!RamStartupIdentityRules.IsWritableApproval(location)) throw new UnauthorizedAccessException();
            var written = new RamRegistrySnapshot
            {
                KeyExisted = true, ValueExisted = true, Kind = "Binary", DataBase64 = Convert.ToBase64String(data),
            };
            if (ByValueName != null) ByValueName[location.ValueName] = written;
            else Current = written;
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
        public bool FailAllSaves { get; set; }
        public int FailOnSaveNumber { get; set; } // 0 = nunca; falha quando SaveCount atinge este número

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
            if (FailAllSaves || (FailOnSaveNumber > 0 && SaveCount == FailOnSaveNumber))
                throw new IOException("persistência simulada falhou");
            state.UpdatedAtUtc = Now;
            var errors = RamOptimizerStateValidator.Validate(state);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" · ", errors));
            State = state;
        }
    }
}
