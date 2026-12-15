using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class RamOptimizerStateTests
{
    [Fact]
    public void Pasta_inexistente_gera_estado_novo_sem_criar_arquivo()
    {
        using var temp = new RamOptimizerTestDirectory();
        string path = temp.Path("estado.json");
        var store = new RamJsonStateStore(path, new RamOptimizerTestClock());

        var result = store.Load();

        Assert.Equal(RamStateLoadStatus.New, result.Status);
        Assert.True(result.Usable);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public void Save_e_load_preservam_perfil_backup_diario_e_historico()
    {
        using var temp = new RamOptimizerTestDirectory();
        var clock = new RamOptimizerTestClock();
        var store = new RamJsonStateStore(temp.Path("estado.json"), clock);
        var state = RamOptimizerState.CreateNew(clock.UtcNow);
        state.SelectedProfile = RamProfileKind.Balanced8;
        state.AppliedProfile = RamProfileKind.Balanced8;
        state.Status = RamOptimizerStatus.Applied;
        state.BootId = "boot-teste";
        state.Preferences.Add(new RamProfilePreference
        {
            Profile = RamProfileKind.Balanced8,
            StartupIds = new List<string> { "startup-1" },
        });
        var change = ValidChange();
        state.Changes.Add(change);
        state.ActiveOperation = new RamOperationRecord
        {
            OperationId = "operation-1",
            Kind = RamOperationKind.ApplyProfile,
            Status = RamOperationStatus.InProgress,
            Profile = RamProfileKind.Balanced8,
            StartedAtUtc = clock.UtcNow,
            Items = new List<RamStartupChange> { change },
        };
        state.History.Add(new RamOperationRecord
        {
            OperationId = "operation-old",
            Kind = RamOperationKind.Restore,
            Status = RamOperationStatus.Restored,
            StartedAtUtc = clock.UtcNow.AddMinutes(-10),
            CompletedAtUtc = clock.UtcNow.AddMinutes(-9),
        });

        store.Save(state);
        var loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Loaded, loaded.Status);
        Assert.NotNull(loaded.State);
        Assert.Equal(RamProfileKind.Balanced8, loaded.State!.SelectedProfile);
        Assert.Equal("boot-teste", loaded.State.BootId);
        Assert.Single(loaded.State.Changes);
        Assert.Equal(change.Original.DataBase64, loaded.State.Changes[0].Original.DataBase64);
        Assert.Equal(RamOperationStatus.InProgress, loaded.State.ActiveOperation!.Status);
        Assert.Single(loaded.State.History);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(store.FilePath)!, "*.tmp"));
    }

    [Fact]
    public void Segunda_gravacao_cria_backup_atomico_da_versao_anterior()
    {
        using var temp = new RamOptimizerTestDirectory();
        var clock = new RamOptimizerTestClock();
        var store = new RamJsonStateStore(temp.Path("estado.json"), clock);
        var state = RamOptimizerState.CreateNew(clock.UtcNow);
        state.SelectedProfile = RamProfileKind.Essential4;
        store.Save(state);

        clock.Advance(TimeSpan.FromMinutes(1));
        state.SelectedProfile = RamProfileKind.Performance16;
        store.Save(state);

        Assert.True(File.Exists(store.BackupFilePath));
        var backup = new RamJsonStateStore(store.BackupFilePath, clock).Load();
        Assert.Equal(RamStateLoadStatus.Loaded, backup.Status);
        Assert.Equal(RamProfileKind.Essential4, backup.State!.SelectedProfile);
        Assert.Equal(RamProfileKind.Performance16, store.Load().State!.SelectedProfile);
    }

    [Fact]
    public void Principal_corrompido_usa_backup_sem_sobrescrever_o_arquivo()
    {
        using var temp = new RamOptimizerTestDirectory();
        var clock = new RamOptimizerTestClock();
        var store = new RamJsonStateStore(temp.Path("estado.json"), clock);
        var state = RamOptimizerState.CreateNew(clock.UtcNow);
        state.SelectedProfile = RamProfileKind.Essential4;
        store.Save(state);
        clock.Advance(TimeSpan.FromSeconds(1));
        store.Save(state); // cria o .bak íntegro
        File.WriteAllText(store.FilePath, "{ json corrompido");

        var loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Recovered, loaded.Status);
        Assert.True(loaded.Usable);
        Assert.Equal("{ json corrompido", File.ReadAllText(store.FilePath));
        Assert.Contains(loaded.Messages, message => message.Contains("recuperado", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Corrupcao_sem_backup_bloqueia_save_e_preserve_o_original()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("estado.json"), new RamOptimizerTestClock());
        store.Save(RamOptimizerState.CreateNew(DateTimeOffset.UtcNow));
        File.WriteAllText(store.FilePath, "conteúdo inválido");

        var loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Corrupt, loaded.Status);
        Assert.Null(loaded.State);
        Assert.Equal("conteúdo inválido", File.ReadAllText(store.FilePath));
        Assert.Throws<InvalidOperationException>(() => store.Save(RamOptimizerState.CreateNew(DateTimeOffset.UtcNow)));
        Assert.Equal("conteúdo inválido", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Principal_e_backup_corrompidos_nao_sao_substituidos()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("estado.json"), new RamOptimizerTestClock());
        var state = RamOptimizerState.CreateNew(DateTimeOffset.UtcNow);
        store.Save(state);
        store.Save(state);
        File.WriteAllText(store.FilePath, "principal inválido");
        File.WriteAllText(store.BackupFilePath, "backup inválido");

        var loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Corrupt, loaded.Status);
        Assert.Equal("principal inválido", File.ReadAllText(store.FilePath));
        Assert.Equal("backup inválido", File.ReadAllText(store.BackupFilePath));
    }

    [Fact]
    public void Alteracao_do_json_sem_atualizar_checksum_e_detectada()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("estado.json"), new RamOptimizerTestClock());
        var state = RamOptimizerState.CreateNew(DateTimeOffset.UtcNow);
        state.SelectedProfile = RamProfileKind.Essential4;
        store.Save(state);
        string json = File.ReadAllText(store.FilePath);
        File.WriteAllText(store.FilePath, json.Replace("Essential4", "Performance16"));

        var loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Corrupt, loaded.Status);
        Assert.Contains(loaded.Messages, message => message.Contains("checksum", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Arquivo_em_uso_nao_e_tratado_como_corrupcao()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("estado.json"), new RamOptimizerTestClock());
        store.Save(RamOptimizerState.CreateNew(DateTimeOffset.UtcNow));
        string before = File.ReadAllText(store.FilePath);

        RamStateLoadResult loaded;
        // Outro processo (antivírus, sincronização) segurando o arquivo com acesso exclusivo.
        using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Unavailable, loaded.Status);
        Assert.Null(loaded.State);
        Assert.Contains(loaded.Messages, message => message.Contains("em uso", StringComparison.OrdinalIgnoreCase));
        // Nada foi apagado, renomeado ou marcado como corrompido.
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.False(File.Exists(store.BackupFilePath));

        // Sem a trava, a gravação volta a funcionar normalmente.
        store.Save(RamOptimizerState.CreateNew(DateTimeOffset.UtcNow));
        Assert.Equal(RamStateLoadStatus.Loaded, store.Load().Status);
    }

    [Fact]
    public void Gravacoes_concorrentes_mantem_o_arquivo_integro()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("estado.json"), new RamOptimizerTestClock());

        Parallel.For(0, 16, i =>
        {
            var state = RamOptimizerState.CreateNew(DateTimeOffset.UtcNow);
            state.SelectedProfile = i % 2 == 0 ? RamProfileKind.Essential4 : RamProfileKind.Balanced8;
            store.Save(state);
        });

        var loaded = store.Load();

        Assert.Equal(RamStateLoadStatus.Loaded, loaded.Status);
        Assert.True(loaded.Usable);
        Assert.Empty(Directory.GetFiles(temp.Path(""), "*.tmp"));
    }

    [Fact]
    public void Schema_desconhecido_e_recusado_antes_de_gravar()
    {
        using var temp = new RamOptimizerTestDirectory();
        var store = new RamJsonStateStore(temp.Path("estado.json"), new RamOptimizerTestClock());
        var state = RamOptimizerState.CreateNew(DateTimeOffset.UtcNow);
        state.SchemaVersion = 999;

        Assert.Throws<InvalidOperationException>(() => store.Save(state));
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void Validador_rejeita_enum_e_listas_invalidas()
    {
        var state = RamOptimizerState.CreateNew(DateTimeOffset.UtcNow);
        state.Status = (RamOptimizerStatus)999;
        state.Changes = null!;

        var errors = RamOptimizerStateValidator.Validate(state);

        Assert.Contains(errors, error => error.Contains("estado da otimização", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("lista de alterações", StringComparison.Ordinal));
    }

    [Fact]
    public void Estado_recuperado_pode_ser_salvo_depois_de_acao_explicita()
    {
        using var temp = new RamOptimizerTestDirectory();
        var clock = new RamOptimizerTestClock();
        var store = new RamJsonStateStore(temp.Path("estado.json"), clock);
        var state = RamOptimizerState.CreateNew(clock.UtcNow);
        store.Save(state);
        store.Save(state);
        File.WriteAllText(store.FilePath, "inválido");
        var recovered = store.Load();
        Assert.Equal(RamStateLoadStatus.Recovered, recovered.Status);

        store.Save(recovered.State!);

        Assert.Equal(RamStateLoadStatus.Loaded, store.Load().Status);
    }

    private static RamStartupChange ValidChange()
    {
        var source = new RamRegistryLocation
        {
            Hive = RamRegistryHiveKind.CurrentUser,
            View = RamRegistryViewKind.Default,
            KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run",
            ValueName = "AppTeste",
        };
        var approval = new RamRegistryLocation
        {
            Hive = RamRegistryHiveKind.CurrentUser,
            View = RamRegistryViewKind.Default,
            KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
            ValueName = "AppTeste",
        };
        return new RamStartupChange
        {
            Id = "change-1",
            OperationId = "operation-1",
            Profile = RamProfileKind.Balanced8,
            Status = RamChangeStatus.Applied,
            Identity = new RamStartupIdentity
            {
                Id = "startup-1",
                SourceKind = RamStartupSourceKind.CurrentUserRun,
                Source = source,
                Approval = approval,
                SourceFingerprint = "fingerprint-1",
            },
            Original = new RamRegistrySnapshot
            {
                KeyExisted = true,
                ValueExisted = true,
                Kind = "Binary",
                DataBase64 = Convert.ToBase64String(new byte[12]),
            },
            Applied = new RamRegistrySnapshot
            {
                KeyExisted = true,
                ValueExisted = true,
                Kind = "Binary",
                DataBase64 = Convert.ToBase64String(new byte[12]),
            },
        };
    }
}

internal sealed class RamOptimizerTestClock : IRamClock
{
    public RamOptimizerTestClock()
        => UtcNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    public DateTimeOffset UtcNow { get; private set; }
    public void Advance(TimeSpan amount) => UtcNow = UtcNow.Add(amount);
}

internal sealed class RamOptimizerTestDirectory : IDisposable
{
    private readonly string _root = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "GuiTech-RamOptimizerTests", Guid.NewGuid().ToString("N"));

    public string Path(string fileName) => System.IO.Path.Combine(_root, fileName);

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }
}
