using System.IO;
using System.Windows;

namespace GuiTech;

/// <summary>Seção ANR FG (frame generation) do perfil do jogo, na aba Gui_Tech JOGOS.</summary>
public partial class MainWindow
{
    private bool _anrBusy;

    /// <summary>Pasta que recebe os arquivos: a do .exe escolhido/detectado, senão a pasta de instalação da loja.</summary>
    private string? CurrentGameDir(LibGame g)
    {
        string? exe = _lp?.ExePath ?? g.ExePath;
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe)) return Path.GetDirectoryName(exe);
        return !string.IsNullOrWhiteSpace(g.InstallDir) && Directory.Exists(g.InstallDir) ? g.InstallDir : null;
    }

    private void RefreshAnrUi(LibGame g, GameProfile p)
    {
        if (LAnrStatus == null) return;
        string? dir = CurrentGameDir(g);
        if (dir == null)
        {
            LAnrStatus.Text = "Pasta do jogo não encontrada. Escolha o .exe em Desempenho.";
            BtnAnrInstall.Visibility = Visibility.Collapsed;
            BtnAnrRemove.Visibility = Visibility.Collapsed;
            return;
        }

        var info = AnrInstaller.Inspect(dir);
        bool installed = info.State == AnrInstallState.Installed;
        bool running = info.GameRunning;
        BtnAnrInstall.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        BtnAnrRemove.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        switch (info.State)
        {
            case AnrInstallState.Installed:
                LAnrStatus.Text = $"Instalado · ANR FG {AnrInstaller.PackageVersion} · OptiScaler como {info.Proxy}" +
                    (running ? $" · jogo aberto ({info.RunningProcess}) — feche para remover." : " · ative o Frame Generation (DLSS) no jogo.");
                break;
            case AnrInstallState.ThirdPartyOptiScaler:
                LAnrStatus.Text = "Há um OptiScaler de terceiros nesta pasta (sem nr_fg_install.json): o pacote full não o altera. " +
                    "Para esse caso existe o pacote add-on oficial do ANR." + (running ? $" · jogo aberto ({info.RunningProcess})." : "");
                break;
            default:
                LAnrStatus.Text = "Não instalado." + (running
                    ? $" Jogo aberto ({info.RunningProcess}): feche-o para instalar."
                    : " Feche o jogo antes de instalar; o efeito vale ao abrir de novo.");
                break;
        }
        BtnAnrInstall.IsEnabled = !_anrBusy && !running && info.State == AnrInstallState.NotInstalled;
        BtnAnrRemove.IsEnabled = !_anrBusy && !running && installed;
    }

    private async void BtnAnrInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_anrBusy || _lg == null || _lp == null) return;
        var g = _lg;
        var p = _lp;
        string? dir = CurrentGameDir(g);
        if (dir == null) { LStatus.Text = "ANR FG: pasta do jogo não encontrada."; return; }

        var ask = MessageBox.Show(this,
            $"Instalar o ANR FG (Apex Neural Rendering {AnrInstaller.PackageVersion}) neste jogo?\n\n" +
            $"{dir}\n\n" +
            "O pacote oficial embutido neste programa copia o OptiScaler (como dxgi.dll, ou winmm.dll em jogos Vulkan) " +
            "e o nvngx_dlssg.dll do ANR para a pasta do jogo. O jogo precisa estar fechado; os arquivos originais são " +
            "guardados em OptiScaler\\nr_fg_backup e o botão Remover restaura tudo.\n\n" +
            "ATENÇÃO: não use em jogos online com anticheat (EasyAntiCheat, BattlEye etc.) — risco de banimento.\n\nContinuar?",
            "Gui_Tech JOGOS · ANR FG", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (ask != MessageBoxResult.Yes) return;

        _anrBusy = true;
        RefreshAnrUi(g, p);
        try
        {
            LStatus.Text = "Instalando o ANR FG…";
            var r = await Task.Run(() => AnrInstaller.InstallFromEmbedded(dir));
            LStatus.Text = $"ANR FG instalado em {dir} (OptiScaler como {r.Proxy}). " +
                "Abra o jogo e ative o Frame Generation (a opção da NVIDIA, onde houver várias)." +
                (r.KeptIni ? " O nr_fg.ini que você já tinha foi mantido." : "") +
                (r.MissingVcRuntime.Count > 0
                    ? $" Aviso: falta o Visual C++ 2015–2022 x64 ({string.Join(", ", r.MissingVcRuntime)})."
                    : "");
        }
        catch (Exception ex) { LStatus.Text = "ANR FG: " + ex.Message; }
        finally
        {
            _anrBusy = false;
            RefreshAnrUi(g, p);
        }
    }

    private async void BtnAnrRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_anrBusy || _lg == null || _lp == null) return;
        var g = _lg;
        var p = _lp;
        string? dir = CurrentGameDir(g);
        if (dir == null) { LStatus.Text = "ANR FG: pasta do jogo não encontrada."; return; }

        var ask = MessageBox.Show(this,
            "Remover o ANR FG deste jogo e restaurar os arquivos originais (dxgi.dll/winmm.dll e OptiScaler.ini)?\n\n" +
            $"{dir}\n\nO jogo precisa estar fechado.",
            "Gui_Tech JOGOS · ANR FG", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;

        _anrBusy = true;
        RefreshAnrUi(g, p);
        try
        {
            LStatus.Text = "Removendo o ANR FG…";
            await Task.Run(() => AnrInstaller.Uninstall(dir));
            LStatus.Text = $"ANR FG removido de {dir}. Os arquivos originais foram restaurados.";
        }
        catch (Exception ex) { LStatus.Text = "ANR FG: " + ex.Message; }
        finally
        {
            _anrBusy = false;
            RefreshAnrUi(g, p);
        }
    }
}
