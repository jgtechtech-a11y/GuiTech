using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class RamOptimizerIsolationTests
{
    [Fact]
    public void Sem_override_o_diretorio_padrao_permanece_appdata_guitech()
    {
        string expected = Path.Combine(@"C:\Users\Teste\AppData\Roaming", "GuiTech");
        Assert.Equal(expected, AppSettings.ResolveDataFolder(null, @"C:\Users\Teste\AppData\Roaming"));
        Assert.Equal(expected, AppSettings.ResolveDataFolder("  ", @"C:\Users\Teste\AppData\Roaming"));
    }

    [Fact]
    public void Override_de_teste_e_usado_integralmente()
    {
        string expected = Path.GetFullPath(@"C:\Temp\GuiTech-D5");
        Assert.Equal(expected, AppSettings.ResolveDataFolder(expected, @"C:\Users\Teste\AppData\Roaming"));
    }

    [Fact]
    public void Nome_da_variavel_de_isolamento_e_estavel()
    {
        Assert.Equal("GUITECH_DATA_DIR", AppSettings.DataDirectoryEnvironmentVariable);
    }

    [Fact]
    public void Diretorio_temporario_valido_e_normalizado()
    {
        string candidate = Path.Combine(Path.GetTempPath(), "GuiTech-D51", "dados");
        string resolved = GuiTechTestIsolation.ValidateDataDirectory(candidate, Path.GetTempPath());
        Assert.Equal(Path.GetFullPath(candidate), resolved);
    }

    [Fact]
    public void Propria_raiz_isolada_e_aceita_como_contida()
    {
        string root = Path.Combine(Path.GetTempPath(), "GuiTech-D51-root");
        GuiTechTestIsolation.EnsureContainedPath(root, root);
        GuiTechTestIsolation.EnsureContainedPath(root, Path.Combine(root, "settings.json"));
    }

    [Fact]
    public void Ausencia_de_diretorio_e_raiz_do_temp_sao_recusadas()
    {
        Assert.Throws<InvalidOperationException>(() => GuiTechTestIsolation.ValidateDataDirectory(null, Path.GetTempPath()));
        Assert.Throws<InvalidOperationException>(() => GuiTechTestIsolation.ValidateDataDirectory(Path.GetTempPath(), Path.GetTempPath()));
    }

    [Fact]
    public void Caminho_externo_ou_escapando_da_raiz_e_bloqueado()
    {
        string external = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GuiTech", "settings.json");
        Assert.Throws<UnauthorizedAccessException>(() => GuiTechTestIsolation.EnsureContainedPath(Path.GetTempPath(), external));
        Assert.Throws<UnauthorizedAccessException>(() => GuiTechTestIsolation.EnsureContainedPath(
            Path.Combine(Path.GetTempPath(), "GuiTech-D51"), Path.GetTempPath()));
    }

    [Fact]
    public void Modo_normal_preserva_migracao_e_nao_aplica_contencao()
    {
        GuiTechTestIsolation.Initialize(false);

        Assert.False(GuiTechTestIsolation.IsTestMode);
        Assert.True(GuiTechTestIsolation.PersistentOperationsAllowed(false));
        Assert.True(App.ShouldMigrateAutoStart(false));
        Assert.False(App.ShouldMigrateAutoStart(true));
        GuiTechTestIsolation.EnsureWritablePath(Path.Combine(Path.GetTempPath(), "arquivo-normal.json"));
    }

    [Fact]
    public void Inicializacao_da_contencao_ocorre_antes_da_janela_e_da_migracao()
    {
        string code = ProjectFile("App.xaml.cs");
        int isolation = code.IndexOf("GuiTechTestIsolation.Initialize(teste);", StringComparison.Ordinal);
        int window = code.IndexOf("new MainWindow()", StringComparison.Ordinal);

        Assert.True(isolation >= 0 && window > isolation);
        Assert.Contains("if (ShouldMigrateAutoStart(teste)) Task.Run(AutoStart.MigrateIfNeeded);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Bloqueios_amd_precedem_qualquer_chamada_da_api()
    {
        string oc = ProjectFile("MainWindow.Oc.cs");
        string fan = ProjectFile("MainWindow.Fan.cs");

        Assert.Contains("Integração AMD desativada no modo --teste", oc, StringComparison.Ordinal);
        Assert.Contains("Perfis AMD não são aplicados no modo --teste", oc, StringComparison.Ordinal);
        Assert.Contains("Integração AMD desativada no modo --teste", fan, StringComparison.Ordinal);
        Assert.Contains("Curvas AMD não são aplicadas no modo --teste", fan, StringComparison.Ordinal);
        Assert.Contains("if (GuiTechTestIsolation.IsTestMode)", oc, StringComparison.Ordinal);
        Assert.Contains("if (GuiTechTestIsolation.IsTestMode) return;", fan, StringComparison.Ordinal);
        Assert.Contains("if (GuiTechTestIsolation.IsTestMode)", fan, StringComparison.Ordinal);
    }

    [Fact]
    public void Escritas_de_registro_e_inicializacao_possuem_guardas_centralizadas()
    {
        string autoStart = ProjectFile("AutoStart.cs");
        string startup = ProjectFile("StartupManager.cs");
        string weekly = ProjectFile("WeeklyCheckup.cs");
        string ramRegistry = ProjectFile("RamOptimizer.Startup.cs");

        Assert.Contains("if (GuiTechTestIsolation.IsTestMode) return;", autoStart, StringComparison.Ordinal);
        Assert.Contains("ThrowIfPersistentOperationBlocked", autoStart, StringComparison.Ordinal);
        Assert.Contains("ThrowIfPersistentOperationBlocked", startup, StringComparison.Ordinal);
        Assert.Contains("ThrowIfPersistentOperationBlocked", weekly, StringComparison.Ordinal);
        Assert.Contains("ThrowIfPersistentOperationBlocked", ramRegistry, StringComparison.Ordinal);
    }

    [Fact]
    public void Salvamentos_de_configuracao_passam_pela_contencao()
    {
        string settings = ProjectFile("AppSettings.cs");
        string state = ProjectFile("RamOptimizer.State.cs");
        string debloat = ProjectFile("DebloatBackup.cs");

        Assert.Contains("GuiTechTestIsolation.EnsureWritablePath(FilePath);", settings, StringComparison.Ordinal);
        Assert.Contains("GuiTechTestIsolation.EnsureWritablePath(_filePath);", state, StringComparison.Ordinal);
        Assert.Contains("GuiTechTestIsolation.EnsureWritablePath(FilePath);", debloat, StringComparison.Ordinal);
    }

    private static string ProjectFile(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, name);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
            directory = directory.Parent;
        }
        throw new FileNotFoundException($"Arquivo não encontrado: {name}");
    }
}
