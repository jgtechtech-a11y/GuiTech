using System.IO;
using System.Text;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>ANR FG: porte do install.ps1/uninstall.ps1 — proxy, backup, restauração e pacote embutido.</summary>
public sealed class AnrInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GuiTechTests", "anr-" + Guid.NewGuid().ToString("N"));

    public AnrInstallerTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private string NewDir(string name)
    {
        string d = Path.Combine(_root, name);
        Directory.CreateDirectory(d);
        return d;
    }

    private static string Jogo(string dir, bool comOriginais = true, string exeText = "game")
    {
        string game = Path.Combine(dir, "game");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "game.exe"), exeText);
        if (comOriginais)
        {
            File.WriteAllText(Path.Combine(game, "dxgi.dll"), "original-dxgi");
            File.WriteAllText(Path.Combine(game, "OptiScaler.ini"), "original-ini");
        }
        return game;
    }

    private string Pacote()
    {
        string root = NewDir("pkg");
        string game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(game, "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg"));
        File.WriteAllText(Path.Combine(game, "dxgi.dll"), "anr-dxgi");
        File.WriteAllText(Path.Combine(game, "OptiScaler.ini"), "anr-ini");
        File.WriteAllText(Path.Combine(game, "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg", "nvngx_dlssg.dll"), "provider");
        File.WriteAllText(Path.Combine(game, "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg", "nr_fg.ini"), "default-ini");
        return root;
    }

    [Fact]
    public void Instala_copia_proxy_guarda_backup_e_marca_instalado()
    {
        string jogo = Jogo(NewDir("j1"));
        string pkg = Pacote();

        var r = AnrInstaller.Install(jogo, pkg);

        Assert.Equal("dxgi.dll", r.Proxy);
        Assert.False(r.KeptIni);
        Assert.Equal("anr-dxgi", File.ReadAllText(Path.Combine(jogo, "dxgi.dll")));
        Assert.Equal("anr-ini", File.ReadAllText(Path.Combine(jogo, "OptiScaler.ini")));
        Assert.True(File.Exists(Path.Combine(jogo, "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg", "nvngx_dlssg.dll")));
        Assert.Equal("original-dxgi", File.ReadAllText(Path.Combine(jogo, "OptiScaler", "nr_fg_backup", "dxgi.dll")));
        Assert.Equal("original-ini", File.ReadAllText(Path.Combine(jogo, "OptiScaler", "nr_fg_backup", "OptiScaler.ini")));
        Assert.True(File.Exists(Path.Combine(jogo, "OptiScaler", "nr_fg_install.json")));

        var info = AnrInstaller.Inspect(jogo);
        Assert.Equal(AnrInstallState.Installed, info.State);
        Assert.Equal("dxgi.dll", info.Proxy);
        Assert.False(info.GameRunning);
    }

    [Fact]
    public void Desinstalar_restaura_originais_e_remove_a_pasta_OptiScaler()
    {
        string jogo = Jogo(NewDir("j2"));
        AnrInstaller.Install(jogo, Pacote());

        AnrInstaller.Uninstall(jogo);

        Assert.Equal("original-dxgi", File.ReadAllText(Path.Combine(jogo, "dxgi.dll")));
        Assert.Equal("original-ini", File.ReadAllText(Path.Combine(jogo, "OptiScaler.ini")));
        Assert.False(Directory.Exists(Path.Combine(jogo, "OptiScaler")));
        Assert.Equal(AnrInstallState.NotInstalled, AnrInstaller.Inspect(jogo).State);
    }

    [Fact]
    public void Desinstalar_sem_originais_apaga_o_proxy_copiado()
    {
        string jogo = Jogo(NewDir("j3"), comOriginais: false);
        AnrInstaller.Install(jogo, Pacote());

        AnrInstaller.Uninstall(jogo);

        Assert.False(File.Exists(Path.Combine(jogo, "dxgi.dll")));
        Assert.False(File.Exists(Path.Combine(jogo, "OptiScaler.ini")));
        Assert.True(File.Exists(Path.Combine(jogo, "game.exe")));
    }

    [Fact]
    public void Reinstalar_mantem_nr_fg_ini_e_o_proxy_anterior()
    {
        string jogo = Jogo(NewDir("j4"));
        var pkg = Pacote();
        AnrInstaller.Install(jogo, pkg);
        string ini = Path.Combine(jogo, "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg", "nr_fg.ini");
        File.WriteAllText(ini, "meu-ajuste");

        var r = AnrInstaller.Install(jogo, pkg);

        Assert.True(r.KeptIni);
        Assert.Equal("dxgi.dll", r.Proxy);
        Assert.Equal("meu-ajuste", File.ReadAllText(ini));
    }

    [Fact]
    public void OptiScaler_de_terceiros_e_detectado_e_nao_e_alterado()
    {
        string jogo = Jogo(NewDir("j5"));
        Directory.CreateDirectory(Path.Combine(jogo, "OptiScaler"));
        File.WriteAllText(Path.Combine(jogo, "OptiScaler", "alheio.txt"), "nao mexer");

        Assert.Equal(AnrInstallState.ThirdPartyOptiScaler, AnrInstaller.Inspect(jogo).State);
        var ex = Assert.Throws<InvalidOperationException>(() => AnrInstaller.Install(jogo, Pacote()));
        Assert.Contains("OptiScaler", ex.Message);
        Assert.True(File.Exists(Path.Combine(jogo, "OptiScaler", "alheio.txt")));
        Assert.Equal("original-dxgi", File.ReadAllText(Path.Combine(jogo, "dxgi.dll")));
    }

    [Fact]
    public void Detecta_proxy_winmm_em_jogo_so_vulkan()
    {
        string a = Jogo(NewDir("p1"), comOriginais: false, exeText: "import vulkan-1.dll e mais nada");
        Assert.Equal("winmm.dll", AnrInstaller.DetectProxy(a));

        string b = Jogo(NewDir("p2"), comOriginais: false, exeText: "vulkan-1.dll e d3d12.dll");
        Assert.Equal("dxgi.dll", AnrInstaller.DetectProxy(b));
    }

    [Fact]
    public void Detecta_referencia_utf16_sem_diferenciar_caixa()
    {
        string jogo = Jogo(NewDir("p3"), comOriginais: false);
        File.WriteAllBytes(Path.Combine(jogo, "game.exe"), Encoding.Unicode.GetBytes("VULKAN-1.DLL"));

        Assert.Equal("winmm.dll", AnrInstaller.DetectProxy(jogo));
    }

    [Fact]
    public void Versao_do_jogo_sem_executavel_e_recusada()
    {
        string vazia = NewDir("vazia");
        var ex = Assert.Throws<InvalidOperationException>(() => AnrInstaller.Install(vazia, Pacote()));
        Assert.Contains(".exe", ex.Message);
    }

    [Fact]
    public void Uninstall_sem_instalacao_falha_sem_alterar_nada()
    {
        string jogo = Jogo(NewDir("j6"));
        Assert.Throws<InvalidOperationException>(() => AnrInstaller.Uninstall(jogo));
        Assert.Equal("original-dxgi", File.ReadAllText(Path.Combine(jogo, "dxgi.dll")));
    }

    [Fact]
    public void Pacote_embutido_extrai_com_hash_correto()
    {
        string dir = AnrInstaller.EnsurePackageExtracted();

        Assert.True(File.Exists(Path.Combine(dir, "game", "dxgi.dll")));
        Assert.True(File.Exists(Path.Combine(dir, "game", "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg", "nvngx_dlssg.dll")));
        string marker = File.ReadAllText(Path.Combine(dir, "package.sha256")).Trim();
        Assert.Equal(AnrInstaller.PackageZipSha256, marker, ignoreCase: true);
        Assert.Equal(dir, AnrInstaller.EnsurePackageExtracted());
    }
}
