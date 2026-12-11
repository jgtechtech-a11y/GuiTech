using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace GuiTech;

/// <summary>
/// Aviso de versão nova no app: verifica nas Releases do GitHub (uma vez por dia, em background)
/// e, se existir versão mais nova, mostra o banner no topo da Visão geral + um toast.
/// Na versão instalada, o botão baixa o Setup, confere o SHA-256 e executa o instalador
/// (atualização em um clique); na versão portátil, abre a página da release no navegador.
/// </summary>
public partial class MainWindow
{
    private UpdateChecker.Info? _update;
    private bool _updating;
    private bool _installed;

    private async void CheckUpdate()
    {
        var info = await UpdateChecker.CheckAsync();
        if (info == null || !info.HasUpdate) return;
        await Dispatcher.InvokeAsync(() => ShowUpdateBanner(info));
    }

    private void ShowUpdateBanner(UpdateChecker.Info info)
    {
        _update = info;
        _installed = UpdateInstaller.IsInstalled();

        string version = info.Version.TrimStart('v', 'V');
        UpdateTitle.Text = $"Versão {version} disponível";
        UpdateNotes.Text = string.IsNullOrWhiteSpace(info.Notes) ? "" : info.Notes;

        // Sem instalação (rodando o exe solto), baixar o Setup instalaria uma cópia nova em
        // Program Files — nesse caso o botão continua abrindo a release no navegador.
        if (!_installed)
        {
            BtnUpdate.Content = "Baixar no navegador";
            BtnUpdateBrowser.Visibility = Visibility.Collapsed;
        }

        UpdateBanner.Visibility = Visibility.Visible;
        Toast("Atualização disponível", $"A versão {version} do Gui_Tech já está disponível.", "\uE895");
    }

    private void BtnUpdateBrowser_Click(object sender, RoutedEventArgs e) => OpenReleasePage();

    private void OpenReleasePage()
    {
        if (string.IsNullOrEmpty(_update?.Url)) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _update.Url, UseShellExecute = true });
        }
        catch { }
    }

    private async void BtnUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null || _updating) return;

        if (!_installed)
        {
            OpenReleasePage();
            return;
        }

        _updating = true;
        BtnUpdate.IsEnabled = false;
        BtnUpdateBrowser.IsEnabled = false;
        BtnUpdate.Content = "Baixando...";
        UpdateTitle.Text = $"Versão {_update.Version.TrimStart('v', 'V')} disponível";
        UpdateStatus.Visibility = Visibility.Visible;
        UpdateProgressTrack.Visibility = Visibility.Visible;
        UpdateProgress.ScaleX = 0;
        UpdateStatus.Text = "Baixando o instalador...";

        var progress = new Progress<double>(p =>
        {
            double value = Math.Clamp(p, 0, 1);
            UpdateProgress.ScaleX = value;
            UpdateStatus.Text = $"Baixando o instalador... {value * 100:0}%";
        });

        try
        {
            string setup = await UpdateInstaller.DownloadSetupAsync(_update.Version, progress);

            UpdateProgress.ScaleX = 1;
            UpdateStatus.Text = "Baixado e conferido. Abrindo o instalador...";

            // /AUTO: o instalador reabre o Gui_Tech no fim (ver [Code] do instalador.iss).
            // /CLOSEAPPLICATIONS + /NORESTART: fecha o app (que sai logo abaixo) e não reinicia o PC.
            var start = new ProcessStartInfo
            {
                FileName = setup,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /NORESTART /AUTO",
                UseShellExecute = true,
            };

            // Confirma a inicialização de verdade: sem atraso arbitrário. Se o instalador sair
            // logo em seguida (falha/bloqueio), o app NÃO fecha nem aparenta estar atualizando.
            using var setupProcess = Process.Start(start);
            if (setupProcess == null)
            {
                RestoreUpdateButton();
                UpdateStatus.Text = "Não consegui confirmar a abertura do instalador. Tente de novo ou baixe pelo navegador.";
                return;
            }

            bool exitedEarly = await Task.Run(() => setupProcess.WaitForExit(3000));
            if (exitedEarly)
            {
                RestoreUpdateButton();
                UpdateTitle.Text = "Não foi possível atualizar agora";
                UpdateStatus.Text = $"O instalador terminou antes de começar (código 0x{setupProcess.ExitCode:X}). " +
                                    "Nada foi atualizado; tente de novo ou baixe pelo navegador.";
                return;
            }

            UpdateStatus.Text = "Instalador aberto. O Gui_Tech vai fechar para concluir a atualização…";
            Application.Current.Shutdown();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // UAC cancelado: não é falha do download, então basta liberar para tentar de novo.
            RestoreUpdateButton();
            UpdateStatus.Text = "Atualização cancelada. Nada foi alterado.";
        }
        catch (Exception ex)
        {
            RestoreUpdateButton();
            UpdateTitle.Text = "Não foi possível atualizar agora";
            UpdateProgressTrack.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = ex.Message + " Você pode baixar pelo navegador.";
        }
    }

    private void RestoreUpdateButton()
    {
        _updating = false;
        BtnUpdate.IsEnabled = true;
        BtnUpdateBrowser.IsEnabled = true;
        BtnUpdate.Content = "Tentar de novo";
    }

    private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updating) return;

        // O botão é só um ícone (fonte Segoe Fluent/MDL2): o Content nunca muda para texto,
        // senão o glifo vira uma fileira de quadrados. O estado aparece no toast/banner.
        BtnCheckUpdate.IsEnabled = false;
        Toast("Verificar atualização", "Procurando uma versão mais nova…", "\uE895", log: false);
        try
        {
            // Clique explícito: ignora o cache de 24 h e consulta a release agora.
            var info = await UpdateChecker.CheckAsync(force: true);
            if (info == null)
            {
                MessageBox.Show(this,
                    "Não consegui verificar agora. Confira sua conexão com a internet e tente de novo.",
                    "Verificar atualização",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!info.HasUpdate)
            {
                Toast("Tudo em dia", $"Você já está na versão mais recente (v{AppVersion.Display}).", "\uE73E", log: false);
                MessageBox.Show(this,
                    $"O Gui_Tech já está atualizado.\n\nVersão atual: v{AppVersion.Display}",
                    "Verificar atualização",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Tem atualização: baixa e instala sozinho, sem precisar de outro clique.
            string version = info.Version.TrimStart('v', 'V');
            _update = info;
            _installed = UpdateInstaller.IsInstalled();

            if (!_installed)
            {
                // Versão portátil: o Setup instalaria uma cópia nova em Program Files.
                MessageBox.Show(this,
                    $"A versão {version} já está disponível.\n\n" +
                    "Você está usando a versão portátil (sem instalação), então vou abrir a página para baixar o instalador.",
                    "Verificar atualização",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                OpenReleasePage();
                return;
            }

            // O progresso aparece no banner da Visão geral: leva o usuário para lá antes de baixar.
            ShowPage("PageDash");
            Toast("Atualização encontrada", $"Baixando a versão {version}…", "\uE895");
            await IniciarAtualizacao(info);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                $"Não foi possível verificar atualização: {ex.Message}",
                "Verificar atualização",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private async Task IniciarAtualizacao(UpdateChecker.Info info)
    {
        string version = info.Version.TrimStart('v', 'V');
        UpdateTitle.Text = $"Versão {version} disponível";
        UpdateNotes.Text = string.IsNullOrWhiteSpace(info.Notes) ? "" : info.Notes;
        UpdateBanner.Visibility = Visibility.Visible;

        _updating = true;
        BtnUpdate.IsEnabled = false;
        BtnUpdateBrowser.IsEnabled = false;
        BtnUpdate.Content = "Baixando…";
        UpdateStatus.Visibility = Visibility.Visible;
        UpdateProgressTrack.Visibility = Visibility.Visible;
        UpdateProgress.ScaleX = 0;
        UpdateStatus.Text = "Baixando o instalador…";

        var progress = new Progress<double>(p =>
        {
            double value = Math.Clamp(p, 0, 1);
            UpdateProgress.ScaleX = value;
            UpdateStatus.Text = $"Baixando o instalador… {value * 100:0}%";
        });

        try
        {
            string setup = await UpdateInstaller.DownloadSetupAsync(info.Version, progress);

            UpdateProgress.ScaleX = 1;
            UpdateStatus.Text = "Baixado e conferido. Abrindo o instalador…";

            var start = new ProcessStartInfo
            {
                FileName = setup,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /NORESTART /AUTO",
                UseShellExecute = true,
            };

            using var setupProcess = Process.Start(start);
            if (setupProcess == null)
            {
                RestoreUpdateButton();
                UpdateStatus.Text = "Não consegui confirmar a abertura do instalador. Tente de novo ou baixe pelo navegador.";
                return;
            }

            bool exitedEarly = await Task.Run(() => setupProcess.WaitForExit(3000));
            if (exitedEarly)
            {
                RestoreUpdateButton();
                UpdateTitle.Text = "Não foi possível atualizar agora";
                UpdateStatus.Text = $"O instalador terminou antes de começar (código 0x{setupProcess.ExitCode:X}). " +
                                    "Nada foi atualizado; tente de novo ou baixe pelo navegador.";
                return;
            }

            UpdateStatus.Text = "Instalador aberto. O Gui_Tech vai fechar para concluir a atualização…";
            Application.Current.Shutdown();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            RestoreUpdateButton();
            UpdateStatus.Text = "Atualização cancelada. Nada foi alterado.";
        }
        catch (Exception ex)
        {
            RestoreUpdateButton();
            UpdateTitle.Text = "Não foi possível atualizar agora";
            UpdateProgressTrack.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = ex.Message + " Você pode baixar pelo navegador.";
        }
    }
}
