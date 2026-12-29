using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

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
            BtnAnrFgEnabled.Visibility = Visibility.Collapsed;
            LAnrTuning.Visibility = Visibility.Collapsed;
            LScCard.Visibility = Visibility.Collapsed;
            return;
        }

        AnrInspection info;
        try
        {
            info = AnrInstaller.Inspect(dir);
        }
        catch (Exception ex)
        {
            LAnrStatus.Text = "ANR FG: erro ao inspecionar — " + ex.Message;
            BtnAnrInstall.Visibility = Visibility.Collapsed;
            BtnAnrRemove.Visibility = Visibility.Collapsed;
            BtnAnrFgEnabled.Visibility = Visibility.Collapsed;
            LAnrTuning.Visibility = Visibility.Collapsed;
            LScCard.Visibility = Visibility.Collapsed;
            return;
        }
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

        BtnAnrFgEnabled.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        if (installed)
        {
            var opt = OptiScalerConfig.Read(dir);
            string? iniPath = OptiScalerConfig.IniPath(dir);
            bool iniExists = File.Exists(iniPath);
            bool fgOn = opt?.FrameGenEnabled is "true" or "auto";
            BtnAnrFgEnabled.IsChecked = fgOn;
            BtnAnrFgEnabled.Content = fgOn ? "Frame Generation: Ligado" : "Frame Generation: Desligado";
            BtnAnrFgEnabled.IsEnabled = !_anrBusy && !running;
            LAnrStatus.Text += $" | INI: {(iniExists ? "ok" : "não encontrado em " + iniPath)}";
        }

        LoadAnrTuning(dir, installed, running);
        LoadOptiScalerUi(dir, installed, running);
    }

    // ---------------------------------------------------------------- OptiScaler.ini (menu do Insert)

    private sealed class Choice
    {
        public string Value { get; }
        public string Label { get; }
        public Choice(string value, string label) { Value = value; Label = label; }
    }

    private static readonly Choice[] TriChoices =
    {
        new("auto", "Automático (padrão)"), new("true", "Ligado"), new("false", "Desligado"),
    };

    private static readonly Choice[] FgEnabledChoices =
    {
        new("auto", "Automático (segue o jogo)"), new("true", "Ligado"), new("false", "Desligado"),
    };

    private static readonly Choice[] FgInputChoices =
    {
        new("auto", "auto (padrão)"), new("nofg", "nofg (sem FG)"), new("dlssg", "dlssg (DLSS-G/Streamline)"),
        new("nvngxfg", "nvngxfg (DLSS-G + ANR FG)"), new("fsrfg", "fsrfg (FSR 3 FG)"), new("fsrfg30", "fsrfg30 (FSR 3.0 FG)"),
        new("upscaler", "upscaler"), new("xefg", "xefg (XeSS FG)"),
    };

    private static readonly Choice[] FgOutputChoices =
    {
        new("auto", "auto (padrão)"), new("nofg", "nofg (sem FG)"), new("fsrfg", "fsrfg (FSR FG)"),
        new("xefg", "xefg (XeSS FG)"), new("dlssg", "dlssg (DLSS-G)"),
    };

    private static Choice[] NamedChoices(string[] values)
        => values.Select(v => new Choice(v, v == "auto" ? "auto (padrão)" : v)).ToArray();

    private static void SetCombo(ComboBox box, Choice[] choices, string value)
    {
        box.DisplayMemberPath = nameof(Choice.Label);
        box.SelectedValuePath = nameof(Choice.Value);
        var items = choices.ToList();
        if (!items.Any(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase)))
            items.Add(new Choice(value, value));
        box.ItemsSource = items;
        box.SelectedValue = items.First(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase)).Value;
    }

    private static string ComboValue(ComboBox box) => box.SelectedValue as string ?? "auto";

    private void LoadOptiScalerUi(string dir, bool installed, bool running)
    {
        if (LScCard == null) return;
        var opts = installed ? OptiScalerConfig.Read(dir) : null;
        LScCard.Visibility = opts != null ? Visibility.Visible : Visibility.Collapsed;
        if (opts == null) return;

        SetCombo(LScDx11, NamedChoices(OptiScalerConfig.Dx11Upscalers), opts.Dx11Upscaler);
        SetCombo(LScDx12, NamedChoices(OptiScalerConfig.Dx12Upscalers), opts.Dx12Upscaler);
        SetCombo(LScVk, NamedChoices(OptiScalerConfig.VulkanUpscalers), opts.VulkanUpscaler);
        SetCombo(LScInDlss, TriChoices, opts.EnableDlssInputs);
        SetCombo(LScInXess, TriChoices, opts.EnableXeSSInputs);
        SetCombo(LScInFsr2, TriChoices, opts.EnableFsr2Inputs);
        SetCombo(LScInFsr3, TriChoices, opts.EnableFsr3Inputs);
        SetCombo(LScInFfx, TriChoices, opts.EnableFfxInputs);
        SetCombo(LScFgEnabled, FgEnabledChoices, opts.FrameGenEnabled);
        SetCombo(LScFgInput, FgInputChoices, opts.FgInput);
        SetCombo(LScFgOutput, FgOutputChoices, opts.FgOutput);
        LScFgProvider.Text = $"Substituto do nvngx_dlssg: {opts.FgNvngxReplacement} (definido pelo pacote ANR; não é alterado aqui).";
        LScFpsLimit.Text = opts.FramerateLimit;

        bool canEdit = !_anrBusy && !running;
        LScDx11.IsEnabled = LScDx12.IsEnabled = LScVk.IsEnabled = canEdit;
        LScInDlss.IsEnabled = LScInXess.IsEnabled = LScInFsr2.IsEnabled = LScInFsr3.IsEnabled = LScInFfx.IsEnabled = canEdit;
        LScFgEnabled.IsEnabled = LScFgInput.IsEnabled = LScFgOutput.IsEnabled = canEdit;
        LScFpsLimit.IsEnabled = BtnScApply.IsEnabled = canEdit;
        LScStatus.Text = running
            ? "Jogo aberto: feche-o para editar os ajustes."
            : "Os ajustes valem ao reiniciar o jogo depois de aplicar.";
    }

    private void BtnScApply_Click(object sender, RoutedEventArgs e)
    {
        if (_anrBusy || _lg == null || _lp == null) return;
        string? dir = CurrentGameDir(_lg);
        if (dir == null) { LScStatus.Text = "Pasta do jogo não encontrada."; return; }
        try
        {
            var opts = new OptiScalerOptions(
                ComboValue(LScDx11), ComboValue(LScDx12), ComboValue(LScVk),
                ComboValue(LScInDlss), ComboValue(LScInXess), ComboValue(LScInFsr2), ComboValue(LScInFsr3), ComboValue(LScInFfx),
                ComboValue(LScFgEnabled), ComboValue(LScFgInput), ComboValue(LScFgOutput),
                LScFpsLimit.Text, "");
            OptiScalerConfig.Write(dir, opts);
            LScStatus.Text = "Ajustes gravados no OptiScaler.ini. Reinicie o jogo para valer.";
            LStatus.Text = "OptiScaler: ajustes do menu aplicados.";
        }
        catch (Exception ex) { LScStatus.Text = "OptiScaler: " + ex.Message; }
    }

    /// <summary>Mostra/oculta e preenche os campos do nr_fg.ini conforme o estado da instalação.</summary>
    private void LoadAnrTuning(string dir, bool installed, bool running)
    {
        LAnrTuning.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        if (!installed) return;
        EnsureAnrPathItems();

        bool canEdit = !_anrBusy && !running;
        var t = AnrInstaller.ReadTuning(dir);
        if (t == null)
        {
            SetAnrTuningEnabled(false);
            LAnrTuningStatus.Text = "nr_fg.ini não encontrado na pasta do ANR FG.";
            return;
        }
        foreach (var rb in LAnrMaxGenPanel.Children.OfType<RadioButton>())
            rb.IsChecked = string.Equals((string)rb.Tag, t.MaxGenerated.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        LChkAnrSceneCut.IsChecked = t.SceneCut == 1;
        if (!LAnrPathBox.Items.Contains(t.Path)) LAnrPathBox.Items.Add(t.Path);
        LAnrPathBox.SelectedItem = t.Path;
        LAnrNitsBox.Text = t.NitsPerUnit.ToString("0.###", CultureInfo.InvariantCulture);
        SetAnrTuningEnabled(canEdit);
        LAnrTuningStatus.Text = running
            ? "Jogo aberto: feche-o para editar os ajustes."
            : "Os ajustes valem ao reiniciar o jogo depois de aplicar.";
    }

    private void EnsureAnrPathItems()
    {
        if (LAnrPathBox.Items.Count > 0) return;
        foreach (string p in AnrInstaller.AllowedPaths) LAnrPathBox.Items.Add(p);
    }

    private void SetAnrTuningEnabled(bool on)
    {
        foreach (var rb in LAnrMaxGenPanel.Children.OfType<RadioButton>()) rb.IsEnabled = on;
        LChkAnrSceneCut.IsEnabled = on;
        LAnrPathBox.IsEnabled = on;
        LAnrNitsBox.IsEnabled = on;
        BtnAnrApply.IsEnabled = on;
    }

    private void BtnAnrApply_Click(object sender, RoutedEventArgs e)
    {
        if (_anrBusy || _lg == null || _lp == null) return;
        string? dir = CurrentGameDir(_lg);
        if (dir == null) { LAnrTuningStatus.Text = "Pasta do jogo não encontrada."; return; }

        string? tag = LAnrMaxGenPanel.Children.OfType<RadioButton>()
            .FirstOrDefault(r => r.IsChecked == true)?.Tag as string;
        if (!int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxGen))
        {
            LAnrTuningStatus.Text = "Escolha a quantidade de quadros gerados por quadro real.";
            return;
        }
        string calcPath = LAnrPathBox.SelectedItem as string ?? "auto";
        string nitsText = LAnrNitsBox.Text.Trim().Replace(',', '.');
        if (!double.TryParse(nitsText, NumberStyles.Float, CultureInfo.InvariantCulture, out double nits))
        {
            LAnrTuningStatus.Text = "nits_per_unit inválido: informe um número (ex.: 80).";
            return;
        }

        try
        {
            var tuning = new AnrTuning(maxGen, LChkAnrSceneCut.IsChecked == true ? 1 : 0, calcPath, nits);
            AnrInstaller.WriteTuning(dir, tuning);
            LAnrTuningStatus.Text = "Ajustes gravados no nr_fg.ini. Reinicie o jogo para valer.";
            LStatus.Text = "ANR FG: ajustes do nr_fg.ini aplicados.";
        }
        catch (Exception ex) { LAnrTuningStatus.Text = "ANR FG: " + ex.Message; }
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

    private void BtnAnrFgEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (_anrBusy || _lg == null) return;
        string? dir = CurrentGameDir(_lg);
        if (dir == null) { LStatus.Text = "ANR FG: pasta do jogo não encontrada."; return; }
        try
        {
            bool on = BtnAnrFgEnabled.IsChecked == true;
            OptiScalerConfig.SetEnabled(dir, on);
            BtnAnrFgEnabled.Content = on ? "Frame Generation: Ligado" : "Frame Generation: Desligado";

            // Mantém os combos do card OptiScaler sincronizados com o toggle.
            if (LScFgEnabled != null)
                SetCombo(LScFgEnabled, FgEnabledChoices, on ? "true" : "false");
            if (LScFgInput != null)
                SetCombo(LScFgInput, FgInputChoices, on ? "nvngxfg" : "nofg");

            LStatus.Text = $"ANR FG: frame generation {(on ? "ligado" : "desligado")}. " +
                "Feche completamente o jogo e abra de novo para valer.";
        }
        catch (Exception ex) { LStatus.Text = "ANR FG: " + ex.Message; }
    }
}
