using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class RamOptimizerStartupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    // ------------------------------ Inventário e formatos

    [Fact]
    public void Hkcu_run_valido_e_gerenciavel()
    {
        var registry = new FakeRegistry();
        AddRun(registry, "App", Enabled());
        var item = Assert.Single(new WindowsRamStartupInventory(registry, new FakeFiles()).List());

        Assert.True(item.Eligible);
        Assert.Equal(RamStartupItemStatus.Manageable, item.Status);
        Assert.Equal(RamStartupEnableState.Enabled, item.EnableState);
        Assert.Equal("App", item.DisplayName);
        Assert.NotEqual("App", item.Identity.Id);
    }

    [Fact]
    public void Run_once_e_inventariado_como_somente_leitura()
    {
        var registry = new FakeRegistry();
        AddRunOnce(registry, "UmaVez", Enabled());
        var item = Assert.Single(new WindowsRamStartupInventory(registry, new FakeFiles()).List());

        Assert.False(item.Eligible);
        Assert.Equal(RamStartupItemStatus.ReadOnly, item.Status);
        Assert.Equal(RamStartupSourceKind.CurrentUserRunOnce, item.Identity.SourceKind);
    }

    [Fact]
    public void Hklm_e_identificado_mas_nunca_gerenciavel()
    {
        var registry = new FakeRegistry();
        AddMachineRun(registry, "Maquina", Enabled());
        var item = Assert.Single(new WindowsRamStartupInventory(registry, new FakeFiles()).List());

        Assert.False(item.Eligible);
        Assert.Equal(RamStartupItemStatus.ReadOnly, item.Status);
        Assert.Equal(RamRegistryHiveKind.LocalMachine, item.Identity.Approval.Hive);
        Assert.False(RamStartupIdentityRules.IsWritableApproval(item.Identity.Approval));
    }

    [Fact]
    public void Pastas_startup_sao_listadas_como_somente_leitura()
    {
        var files = new FakeFiles
        {
            User =
            {
                new RamStartupFileInfo { FullPath = @"C:\Users\User\Startup\app.lnk", Name = "app.lnk", Target = @"C:\Apps\app.exe" },
            },
            Common =
            {
                new RamStartupFileInfo { FullPath = @"C:\ProgramData\Startup\comum.lnk", Name = "comum.lnk", Target = @"C:\Apps\comum.exe" },
            },
        };
        var items = new WindowsRamStartupInventory(new FakeRegistry(), files).List();

        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Equal(RamStartupItemStatus.ReadOnly, item.Status));
        Assert.All(items, item => Assert.False(item.Eligible));
    }

    [Fact]
    public void Identidades_duplicadas_ficam_ambiguas_e_nao_gerenciaveis()
    {
        var registry = new FakeRegistry();
        AddRun(registry, "Duplicado", Enabled());
        var key = SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.RunPath);
        registry.Sources[key].Add(registry.Sources[key][0]);
        var items = new WindowsRamStartupInventory(registry, new FakeFiles()).List();

        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Equal(RamStartupItemStatus.Ambiguous, item.Status));
        Assert.All(items, item => Assert.False(item.Eligible));
    }

    [Fact]
    public void Fonte_inacessivel_gera_diagnostico_sem_interromper_outras_fontes()
    {
        var registry = new FakeRegistry();
        registry.ThrowSources.Add(SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.RunPath));
        AddRunOnce(registry, "RunOnce", Enabled());
        var items = new WindowsRamStartupInventory(registry, new FakeFiles()).List();

        Assert.Equal(2, items.Count);
        Assert.Contains(items, item => item.Status == RamStartupItemStatus.AccessDenied);
        Assert.Contains(items, item => item.DisplayName == "RunOnce");
    }

    [Fact]
    public void Origem_com_tipo_ou_comando_invalido_nao_e_gerenciavel()
    {
        var registry = new FakeRegistry();
        AddRun(registry, "Invalido", Enabled(), kind: "DWord", command: null);
        var item = Assert.Single(new WindowsRamStartupInventory(registry, new FakeFiles()).List());

        Assert.Equal(RamStartupItemStatus.InvalidData, item.Status);
        Assert.False(item.Eligible);
    }

    [Theory]
    [InlineData(0x02)]
    [InlineData(0x06)]
    public void Formatos_habilitados_02_e_06_sao_aceitos(byte prefix)
    {
        var evaluation = RamStartupBinaryFormat.Evaluate(Enabled(prefix));
        Assert.True(evaluation.Valid);
        Assert.Equal(RamStartupEnableState.Enabled, evaluation.State);
    }

    [Theory]
    [InlineData(0x03)]
    [InlineData(0x07)]
    public void Formatos_desabilitados_03_e_07_com_filetime_sao_aceitos(byte prefix)
    {
        var snapshot = RamStartupBinaryFormat.CreateDisabled(Now);
        var data = RamStartupBinaryFormat.TryGetBytes(snapshot, out var bytes) ? bytes! : throw new Exception();
        data[0] = prefix;
        snapshot.DataBase64 = Convert.ToBase64String(data);

        var evaluation = RamStartupBinaryFormat.Evaluate(snapshot);
        Assert.True(evaluation.Valid);
        Assert.Equal(RamStartupEnableState.Disabled, evaluation.State);
    }

    [Fact]
    public void Valor_ausente_e_estado_distinto_e_habilitado()
    {
        var evaluation = RamStartupBinaryFormat.Evaluate(Missing(keyExists: false));
        Assert.True(evaluation.Valid);
        Assert.True(evaluation.MissingValue);
        Assert.Equal(RamStartupEnableState.Enabled, evaluation.State);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(13)]
    public void Tamanho_diferente_de_doze_bytes_e_recusado(int length)
    {
        var snapshot = new RamRegistrySnapshot
        {
            KeyExisted = true, ValueExisted = true, Kind = "Binary",
            DataBase64 = Convert.ToBase64String(new byte[length]),
        };
        var evaluation = RamStartupBinaryFormat.Evaluate(snapshot);
        Assert.False(evaluation.Valid);
        Assert.Equal(RamStartupApprovalIssue.InvalidLength, evaluation.Issue);
    }

    [Fact]
    public void Tipo_incorreto_base64_corrompido_e_estado_desconhecido_sao_recusados()
    {
        Assert.Equal(RamStartupApprovalIssue.InvalidType,
            RamStartupBinaryFormat.Evaluate(new RamRegistrySnapshot { KeyExisted = true, ValueExisted = true, Kind = "DWord" }).Issue);
        Assert.Equal(RamStartupApprovalIssue.CorruptData,
            RamStartupBinaryFormat.Evaluate(new RamRegistrySnapshot { KeyExisted = true, ValueExisted = true, Kind = "Binary", DataBase64 = "%%" }).Issue);
        var unknown = Enabled();
        var data = Convert.FromBase64String(unknown.DataBase64!);
        data[0] = 0x01;
        unknown.DataBase64 = Convert.ToBase64String(data);
        Assert.Equal(RamStartupApprovalIssue.UnknownState, RamStartupBinaryFormat.Evaluate(unknown).Issue);
    }

    [Fact]
    public void Sufixo_invalido_e_filetime_invalido_sao_recusados()
    {
        var enabled = Enabled();
        var enabledBytes = Convert.FromBase64String(enabled.DataBase64!);
        enabledBytes[4] = 1;
        enabled.DataBase64 = Convert.ToBase64String(enabledBytes);
        Assert.False(RamStartupBinaryFormat.Evaluate(enabled).Valid);

        var disabled = RamStartupBinaryFormat.CreateDisabled(Now);
        disabled.DataBase64 = Convert.ToBase64String(new byte[] { 3, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255 });
        Assert.False(RamStartupBinaryFormat.Evaluate(disabled).Valid);
    }

    [Fact]
    public void Entrada_ja_desativada_nao_e_gerenciavel()
    {
        var registry = new FakeRegistry();
        AddRun(registry, "Desativado", RamStartupBinaryFormat.CreateDisabled(Now));
        var item = Assert.Single(new WindowsRamStartupInventory(registry, new FakeFiles()).List());
        Assert.Equal(RamStartupItemStatus.AlreadyDisabled, item.Status);
        Assert.False(item.Eligible);
    }

    // ------------------------------ Desativação

    [Fact]
    public void Desativacao_valida_persiste_backup_aplica_e_verifica()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Balanced8);

        var result = scenario.Service.Disable(preview, confirmed: true);

        Assert.Equal(RamStartupOperationResultKind.Applied, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Equal(RamStartupEnableState.Disabled,
            RamStartupBinaryFormat.Evaluate(scenario.Registry.Get(scenario.Item.Identity.Approval)).State);
        var change = Assert.Single(scenario.Store.State!.Changes);
        Assert.Equal(RamChangeStatus.Applied, change.Status);
        Assert.Equal(preview.Original.DataBase64, change.Original.DataBase64);
        Assert.Equal(RamOperationStatus.Succeeded, scenario.Store.State.History[^1].Status);
        Assert.True(scenario.Store.State.RestartPending);
    }

    [Fact]
    public void Ausencia_de_confirmacao_nao_le_estado_nem_escreve()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var result = scenario.Service.Disable(preview, confirmed: false);

        Assert.Equal(RamStartupOperationResultKind.Cancelled, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
        Assert.Equal(0, scenario.Store.SaveCount);
    }

    [Fact]
    public void Entrada_somente_leitura_nao_cria_preview_nem_escreve()
    {
        var registry = new FakeRegistry();
        AddMachineRun(registry, "Maquina", Enabled());
        var item = Assert.Single(new WindowsRamStartupInventory(registry, new FakeFiles()).List());
        var service = new RamOptimizerStartupService(new WindowsRamStartupInventory(registry, new FakeFiles()), registry, new FakeStore(), new RamOptimizerTestClock());

        Assert.Throws<InvalidOperationException>(() => service.CreatePreview(item, RamProfileKind.Essential4));
        Assert.Equal(0, registry.WriteAttempts);
    }

    [Fact]
    public void Mudanca_no_registro_depois_da_previa_cancela_sem_escrever()
    {
        var scenario = ServiceScenario(Enabled(0x02));
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        scenario.Registry.Set(preview.Identity.Approval, Enabled(0x06));

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.ExternalConflict, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    [Fact]
    public void Mudanca_no_comando_depois_da_previa_cancela_sem_escrever()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        scenario.Registry.SetRunCommand("App", @"C:\Outro\programa.exe");

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.ExternalConflict, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    [Fact]
    public void Falha_ao_persistir_diario_impede_qualquer_escrita()
    {
        var scenario = ServiceScenario(Enabled());
        scenario.Store.FailOnSaveNumber = 1;
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    [Fact]
    public void Releitura_do_diario_invalida_impede_escrita()
    {
        var scenario = ServiceScenario(Enabled());
        scenario.Store.FailJournalRead = true;
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    [Fact]
    public void Estado_corrompido_impede_desativacao()
    {
        var scenario = ServiceScenario(Enabled());
        scenario.Store.Corrupt = true;
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    [Fact]
    public void Falha_de_escrita_sem_alteracao_e_registrada_sem_rollback_cego()
    {
        var scenario = ServiceScenario(Enabled());
        scenario.Registry.FailOnWrite = true;
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Empty(scenario.Store.State!.Changes);
        Assert.Equal(RamStartupEnableState.Enabled,
            RamStartupBinaryFormat.Evaluate(scenario.Registry.Get(preview.Identity.Approval)).State);
    }

    [Fact]
    public void Escrita_seguida_de_excecao_e_estado_diferente_do_original_e_incerta()
    {
        var scenario = ServiceScenario(Enabled());
        scenario.Registry.WriteThenThrow = true;
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Uncertain, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Equal(RamChangeStatus.Uncertain, Assert.Single(scenario.Store.State!.Changes).Status);
    }

    [Fact]
    public void Falha_na_leitura_posterior_e_incerta_e_nao_tenta_nova_escrita()
    {
        var scenario = ServiceScenario(Enabled());
        scenario.Registry.ThrowAfterWrite = true;
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Uncertain, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Equal(RamChangeStatus.Uncertain, Assert.Single(scenario.Store.State!.Changes).Status);
    }

    [Fact]
    public void Falha_de_acesso_antes_da_escrita_nao_chama_write()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        scenario.Registry.ThrowOnRead = true;

        var result = scenario.Service.Disable(preview, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    // ------------------------------ Restauração

    [Fact]
    public void Restauracao_valida_regrava_o_original_e_remove_alteracao_ativa()
    {
        var scenario = ServiceScenario(Enabled(0x06));
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        string original = preview.Original.DataBase64!;

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Restored, result.Kind);
        Assert.Equal(original, scenario.Registry.Get(preview.Identity.Approval).DataBase64);
        Assert.Empty(scenario.Store.State!.Changes);
        Assert.Equal(2, scenario.Registry.WriteCount);
    }

    [Fact]
    public void Valor_original_ausente_e_removido_sem_apagar_aplicativo()
    {
        var scenario = ServiceScenario(Missing(keyExists: false));
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Restored, result.Kind);
        Assert.Equal(1, scenario.Registry.DeleteValueCount);
        Assert.Equal(1, scenario.Registry.DeleteKeyCount);
        var current = scenario.Registry.Get(preview.Identity.Approval);
        Assert.False(current.KeyExisted);
        Assert.False(current.ValueExisted);
        Assert.Contains(scenario.Registry.Sources[SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default,
            RamStartupIdentityRules.RunPath)], value => value.Name == "App");
    }

    [Fact]
    public void Valor_ausente_em_chave_existente_nao_remove_a_chave()
    {
        var scenario = ServiceScenario(Missing(keyExists: true));
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Restored, result.Kind);
        Assert.Equal(0, scenario.Registry.DeleteKeyCount);
        Assert.True(scenario.Registry.Get(preview.Identity.Approval).KeyExisted);
    }

    [Fact]
    public void Alteracao_externa_impede_restauracao_e_e_preservada()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.Set(preview.Identity.Approval, Enabled(0x06));

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.ExternalConflict, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Equal(0, scenario.Registry.DeleteValueCount);
        Assert.Equal(Enabled(0x06).DataBase64, scenario.Registry.Get(preview.Identity.Approval).DataBase64);
        Assert.Equal(RamChangeStatus.ExternalConflict, scenario.Store.State!.Changes[0].Status);
    }

    [Fact]
    public void Identidade_diferente_impede_restauracao()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.SetRunCommand("App", @"C:\Outro\programa.exe");

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.ExternalConflict, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Equal(0, scenario.Registry.DeleteValueCount);
    }

    [Fact]
    public void Backup_corrompido_impede_restauracao()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Store.State!.Changes[0].Original.DataBase64 = "%%";

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
    }

    [Fact]
    public void Backup_inexistente_e_recusado_sem_escrita()
    {
        var scenario = ServiceScenario(Enabled());
        var result = scenario.Service.Restore("nao-existe", true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(0, scenario.Registry.WriteAttempts);
    }

    [Fact]
    public void Restauracao_sem_confirmacao_nao_escreve()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);

        var result = scenario.Service.Restore(applied.ChangeId!, false);

        Assert.Equal(RamStartupOperationResultKind.Cancelled, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Equal(0, scenario.Registry.DeleteValueCount);
    }

    [Fact]
    public void Falha_de_persistencia_na_restauracao_impede_escrita()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Store.FailOnSaveNumber = scenario.Store.SaveCount + 1;

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
    }

    [Fact]
    public void Falha_de_escrita_na_restauracao_nao_faz_nova_tentativa()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.FailOnWrite = true;

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(2, scenario.Registry.WriteCount);
        Assert.Single(scenario.Store.State!.Changes);
    }

    [Fact]
    public void Falha_de_verificacao_na_restauracao_e_incerta()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.ThrowAfterWrite = true;

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Uncertain, result.Kind);
        Assert.Equal(2, scenario.Registry.WriteCount);
        Assert.Equal(RamChangeStatus.Uncertain, scenario.Store.State!.Changes[0].Status);
    }

    [Fact]
    public void Estado_ja_original_e_reconhecido_sem_escrita()
    {
        var scenario = ServiceScenario(Enabled());
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.Set(preview.Identity.Approval, preview.Original);

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.AlreadyRestored, result.Kind);
        Assert.Equal(1, scenario.Registry.WriteCount);
        Assert.Empty(scenario.Store.State!.Changes);
    }

    [Fact]
    public void Chave_com_outros_valores_nunca_e_excluida_na_restauracao()
    {
        var scenario = ServiceScenario(Missing(keyExists: false));
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.OtherValues = true;

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Uncertain, result.Kind);
        Assert.Equal(1, scenario.Registry.DeleteKeyCount);
        Assert.True(scenario.Registry.Get(preview.Identity.Approval).KeyExisted);
        Assert.True(scenario.Registry.OtherValues);
    }

    [Fact]
    public void Entrada_ambigua_nao_pode_criar_preview_nem_escrever()
    {
        var registry = new FakeRegistry();
        AddRun(registry, "Duplicado", Enabled());
        string key = SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.RunPath);
        registry.Sources[key].Add(registry.Sources[key][0]);
        var inventory = new WindowsRamStartupInventory(registry, new FakeFiles());
        var item = inventory.List().First();
        var service = new RamOptimizerStartupService(inventory, registry, new FakeStore(), new RamOptimizerTestClock());

        Assert.Throws<InvalidOperationException>(() => service.CreatePreview(item, RamProfileKind.Essential4));
        Assert.Equal(0, registry.WriteAttempts);
    }

    [Fact]
    public void Falha_ao_restaurar_ausencia_nao_tenta_excluir_novamente()
    {
        var scenario = ServiceScenario(Missing(keyExists: false));
        var preview = scenario.Service.CreatePreview(scenario.Item, RamProfileKind.Essential4);
        var applied = scenario.Service.Disable(preview, true);
        scenario.Registry.FailOnDelete = true;

        var result = scenario.Service.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Failed, result.Kind);
        Assert.Equal(1, scenario.Registry.DeleteValueCount);
        Assert.Equal(0, scenario.Registry.DeleteKeyCount);
        Assert.Single(scenario.Store.State!.Changes);
    }

    [Fact]
    public void Estado_real_em_json_permite_restaurar_em_nova_instancia_do_servico()
    {
        using var temp = new RamOptimizerTestDirectory();
        var registry = new FakeRegistry();
        AddRun(registry, "App", Enabled());
        var inventory = new WindowsRamStartupInventory(registry, new FakeFiles());
        string path = temp.Path("ram-state.json");
        var clock = new RamOptimizerTestClock();
        var firstService = new RamOptimizerStartupService(inventory, registry, new RamJsonStateStore(path, clock), clock);
        var preview = firstService.CreatePreview(Assert.Single(inventory.List()), RamProfileKind.Balanced8);
        var applied = firstService.Disable(preview, true);
        Assert.Equal(RamStartupOperationResultKind.Applied, applied.Kind);

        var secondService = new RamOptimizerStartupService(inventory, registry, new RamJsonStateStore(path, clock), clock);
        var restored = secondService.Restore(applied.ChangeId!, true);

        Assert.Equal(RamStartupOperationResultKind.Restored, restored.Kind);
        var finalState = new RamJsonStateStore(path, clock).Load();
        Assert.Equal(RamStateLoadStatus.Loaded, finalState.Status);
        Assert.Empty(finalState.State!.Changes);
        Assert.Equal(preview.Original.DataBase64, registry.Get(preview.Identity.Approval).DataBase64);
    }

    // ------------------------------ Fakes e utilitários

    private static ServiceContext ServiceScenario(RamRegistrySnapshot approval)
    {
        var registry = new FakeRegistry();
        AddRun(registry, "App", approval);
        var inventory = new WindowsRamStartupInventory(registry, new FakeFiles());
        var item = Assert.Single(inventory.List());
        var store = new FakeStore();
        var service = new RamOptimizerStartupService(inventory, registry, store, new RamOptimizerTestClock());
        return new ServiceContext(registry, store, service, item);
    }

    private sealed record ServiceContext(
        FakeRegistry Registry,
        FakeStore Store,
        RamOptimizerStartupService Service,
        RamStartupItem Item);

    private static RamRegistrySnapshot Enabled(byte prefix = 0x02)
    {
        var data = new byte[12];
        data[0] = prefix;
        return new RamRegistrySnapshot
        {
            KeyExisted = true, ValueExisted = true, Kind = "Binary", DataBase64 = Convert.ToBase64String(data),
        };
    }

    private static RamRegistrySnapshot Missing(bool keyExists)
        => new() { KeyExisted = keyExists, ValueExisted = false };

    private static void AddRun(FakeRegistry registry, string name, RamRegistrySnapshot approval,
        string kind = "String", string? command = @"C:\Apps\app.exe")
    {
        var identity = RamStartupIdentityRules.CreateRun(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default,
            RamStartupSourceKind.CurrentUserRun, RamStartupIdentityRules.RunPath,
            RamStartupIdentityRules.ApprovedRunPath, name, kind, command ?? "");
        string key = SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.RunPath);
        if (!registry.Sources.TryGetValue(key, out var values)) registry.Sources[key] = values = new List<RamRegistryValueInfo>();
        values.Add(new RamRegistryValueInfo { Name = name, Kind = kind, StringValue = command });
        registry.Set(identity.Approval, approval);
    }

    private static void AddRunOnce(FakeRegistry registry, string name, RamRegistrySnapshot approval)
    {
        string command = @"C:\Apps\once.exe";
        var identity = RamStartupIdentityRules.CreateRun(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default,
            RamStartupSourceKind.CurrentUserRunOnce, RamStartupIdentityRules.RunOncePath,
            RamStartupIdentityRules.ApprovedRunOncePath, name, "String", command);
        registry.Sources[SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.RunOncePath)] =
            new List<RamRegistryValueInfo> { new() { Name = name, Kind = "String", StringValue = command } };
        registry.Set(identity.Approval, approval);
    }

    private static void AddMachineRun(FakeRegistry registry, string name, RamRegistrySnapshot approval)
    {
        string command = @"C:\Apps\machine.exe";
        var identity = RamStartupIdentityRules.CreateRun(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry64,
            RamStartupSourceKind.MachineRun, RamStartupIdentityRules.RunPath,
            RamStartupIdentityRules.ApprovedRunPath, name, "String", command);
        registry.Sources[SourceKey(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry64, RamStartupIdentityRules.RunPath)] =
            new List<RamRegistryValueInfo> { new() { Name = name, Kind = "String", StringValue = command } };
        registry.Set(identity.Approval, approval);
    }

    private static string SourceKey(RamRegistryHiveKind hive, RamRegistryViewKind view, string path)
        => $"{hive}|{view}|{path}";

    private sealed class FakeFiles : IRamStartupFileInventory
    {
        public List<RamStartupFileInfo> User { get; } = new();
        public List<RamStartupFileInfo> Common { get; } = new();
        public IReadOnlyList<RamStartupFileInfo> Read(bool common) => common ? Common : User;
    }

    private sealed class FakeStore : IRamStateStore
    {
        private bool _failNextLoad;
        public RamOptimizerState? State { get; private set; }
        public int SaveCount { get; private set; }
        public int? FailOnSaveNumber { get; set; }
        public bool FailJournalRead { get; set; }
        public bool Corrupt { get; set; }

        public RamStateLoadResult Load()
        {
            if (Corrupt || _failNextLoad)
            {
                _failNextLoad = false;
                return new(RamStateLoadStatus.Corrupt, null, new[] { "corrupção simulada" });
            }
            return State == null
                ? new(RamStateLoadStatus.New, RamOptimizerState.CreateNew(Now), Array.Empty<string>())
                : new(RamStateLoadStatus.Loaded, State, Array.Empty<string>());
        }

        public void Save(RamOptimizerState state)
        {
            SaveCount++;
            if (FailOnSaveNumber == SaveCount) throw new IOException("falha de persistência simulada");
            state.UpdatedAtUtc = Now;
            var errors = RamOptimizerStateValidator.Validate(state);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" · ", errors));
            State = state;
            if (FailJournalRead) _failNextLoad = true;
        }
    }

    private sealed class FakeRegistry : IRamRegistry
    {
        private bool _throwNextRead;
        public Dictionary<string, List<RamRegistryValueInfo>> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, RamRegistrySnapshot> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ThrowSources { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int WriteCount { get; private set; }
        public int DeleteValueCount { get; private set; }
        public int DeleteKeyCount { get; private set; }
        public int WriteAttempts => WriteCount + DeleteValueCount + DeleteKeyCount;
        public bool FailOnWrite { get; set; }
        public bool WriteThenThrow { get; set; }
        public bool ThrowAfterWrite { get; set; }
        public bool ThrowOnRead { get; set; }
        public bool FailOnDelete { get; set; }
        public bool OtherValues { get; set; }

        public IReadOnlyList<RamRegistryValueInfo> ReadValues(RamRegistryHiveKind hive, RamRegistryViewKind view, string keyPath)
        {
            string key = SourceKey(hive, view, keyPath);
            if (ThrowSources.Contains(key)) throw new UnauthorizedAccessException("acesso simulado negado");
            return Sources.TryGetValue(key, out var values) ? values : new List<RamRegistryValueInfo>();
        }

        public RamRegistrySnapshot Read(RamRegistryLocation location)
        {
            if (ThrowOnRead) throw new UnauthorizedAccessException("leitura simulada negada");
            if (_throwNextRead)
            {
                _throwNextRead = false;
                throw new IOException("falha de leitura posterior simulada");
            }
            return Get(location);
        }

        public RamRegistrySnapshot Get(RamRegistryLocation location)
            => Values.TryGetValue(RamStartupIdentityRules.ApprovalKey(location), out var snapshot)
                ? RamStartupBinaryFormat.Clone(snapshot)
                : new RamRegistrySnapshot();

        public void Set(RamRegistryLocation location, RamRegistrySnapshot snapshot)
            => Values[RamStartupIdentityRules.ApprovalKey(location)] = RamStartupBinaryFormat.Clone(snapshot);

        public void WriteBinary(RamRegistryLocation location, byte[] data)
        {
            WriteCount++;
            if (!RamStartupIdentityRules.IsWritableApproval(location)) throw new UnauthorizedAccessException("escopo proibido");
            if (FailOnWrite) throw new IOException("falha de escrita simulada");
            Set(location, new RamRegistrySnapshot
            {
                KeyExisted = true, ValueExisted = true, Kind = "Binary", DataBase64 = Convert.ToBase64String(data),
            });
            if (ThrowAfterWrite) _throwNextRead = true;
            if (WriteThenThrow) throw new IOException("escrita seguida de exceção simulada");
        }

        public void DeleteValue(RamRegistryLocation location)
        {
            DeleteValueCount++;
            if (!RamStartupIdentityRules.IsWritableApproval(location)) throw new UnauthorizedAccessException("escopo proibido");
            if (FailOnDelete) throw new IOException("falha de exclusão simulada");
            Set(location, new RamRegistrySnapshot { KeyExisted = true, ValueExisted = false });
        }

        public void DeleteKeyIfEmpty(RamRegistryLocation location)
        {
            DeleteKeyCount++;
            if (!RamStartupIdentityRules.IsWritableApproval(location)) throw new UnauthorizedAccessException("escopo proibido");
            var current = Get(location);
            if (OtherValues || current.ValueExisted) return;
            Set(location, new RamRegistrySnapshot { KeyExisted = false, ValueExisted = false });
        }

        public void SetRunCommand(string name, string command)
        {
            string key = SourceKey(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.RunPath);
            Sources[key].Single(v => v.Name == name).StringValue = command;
        }
    }
}
