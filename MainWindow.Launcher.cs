using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace GuiTech;

/// <summary>Lista de jogos manuais com persistência transacional: se salvar falhar, a entrada
/// é desfeita e o erro volta ao chamador — nunca sucesso fingido nem estado divergente.</summary>
internal static class LauncherGameList
{
    public static (bool Added, string? Error) TryAddCustomGame(AppSettings settings, string exe, Action<AppSettings> save)
    {
        if (settings.CustomGames.Any(c => c.Exe != null && c.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)))
            return (false, null);

        var entry = new CustomGame { Name = Path.GetFileNameWithoutExtension(exe), Exe = exe };
        settings.CustomGames.Add(entry);
        try
        {
            save(settings);
            return (true, null);
        }
        catch (Exception ex)
        {
            settings.CustomGames.Remove(entry);
            return (false, ex.Message);
        }
    }
}

/// <summary>Aba Gui_Tech JOGOS: lista os jogos instalados, guarda um perfil por jogo e inicia aplicando o perfil.</summary>
public partial class MainWindow
{
    private List<LibGame> _libGames = new();
    private LibGame? _lg;
    private GameProfile? _lp;
    private bool _lLoading, _launcherInited;
    private CancellationTokenSource? _launchCts;
    private readonly Dictionary<string, string?> _exeGuess = new();

    private static readonly (string Label, string Token, string? Hint)[] ExtraPresets =
    {
        ("Pular intro (-novid)", "-novid", null), ("Prioridade alta (-high)", "-high", null), ("Sem limite de FPS (+fps_max 0)", "+fps_max 0", null),
        ("Sem joystick (-nojoy)", "-nojoy", null), ("Abrir console (-console)", "-console", null),
        ("Programas de terceiros (-allow_third_party_software)", "-allow_third_party_software",
         "CS2: libera programas que o modo confiável bloqueia, como a captura de jogo do OBS, ReShade e alguns overlays.\n" +
         "Atenção: a Valve diz que usar esta opção pode reduzir o seu Fator de Confiança (Trust Factor) no matchmaking."),
    };

    private void InitLauncher()
    {
        if (_launcherInited) return;
        _launcherInited = true;
        foreach (var (label, token, hint) in ExtraPresets)
        {
            var b = new Button
            {
                Content = label, Tag = token, Style = (Style)FindResource("OutlineButton"),
                Padding = new Thickness(10, 4, 10, 4), FontSize = 11, Margin = new Thickness(0, 0, 6, 6),
                ToolTip = hint,
            };
            b.Click += (_, _) =>
            {
                string t = (string)b.Tag;
                if (!LExtra.Text.Contains(t, StringComparison.OrdinalIgnoreCase))
                    LExtra.Text = (LExtra.Text.Trim() + " " + t).Trim();
            };
            LExtraPresets.Children.Add(b);
        }
        _ = ScanGamesAsync();
    }

    // ---------------- Lista ----------------

    private async Task ScanGamesAsync()
    {
        BtnScanGames.IsEnabled = false;
        LGameCount.Text = "Procurando seus jogos…";
        try
        {
            var custom = _settings.CustomGames.ToList();
            _libGames = await Task.Run(() => GameLibrary.Scan(custom));
            ApplyGameFilter();
            _ = GameArt.FetchSteamCoversAsync(_libGames.ToList()); // capas que faltam chegam sozinhas
            var byStore = _libGames.GroupBy(g => g.Store).Select(x => $"{x.Key} {x.Count()}");
            LGameCount.Text = _libGames.Count == 0
                ? "Nenhum jogo encontrado. Use + ADICIONAR .EXE para incluir um à mão."
                : $"{_libGames.Count} jogos · {string.Join(" · ", byStore)}";
        }
        catch (Exception ex) { LGameCount.Text = "Falhou: " + ex.Message; }
        finally { BtnScanGames.IsEnabled = true; }
    }

    private void ApplyGameFilter()
    {
        string q = LGameSearch.Text.Trim();
        string? keep = _lg?.Key;
        var list = _libGames.Where(g => q.Length == 0 || g.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        LGameList.ItemsSource = list;
        if (keep != null) LGameList.SelectedItem = list.FirstOrDefault(g => g.Key == keep);
    }

    private void LGameSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (LGameList == null) return;
        ApplyGameFilter();
    }

    private async void BtnScanGames_Click(object sender, RoutedEventArgs e) => await ScanGamesAsync();

    private async void BtnAddExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Programas (*.exe)|*.exe", Title = "Escolha o .exe do jogo" };
        if (dlg.ShowDialog(this) != true) return;
        // Save pode lançar (disco cheio, antivírus segurando o arquivo): sem este limite, a
        // exceção em async void derrubava o app inteiro — e a entrada ficava só na memória.
        var (_, error) = LauncherGameList.TryAddCustomGame(_settings, dlg.FileName, s => s.Save());
        if (error != null) LStatus.Text = "Não foi possível salvar o jogo: " + error;
        await ScanGamesAsync();
        LGameList.SelectedItem = (LGameList.ItemsSource as IEnumerable<LibGame>)?.FirstOrDefault(g => g.Store == "Manual" && g.Id == dlg.FileName);
    }

    // ---------------- Perfil ----------------

    private static void SetChip(Panel panel, string tag)
    {
        var chips = panel.Children.OfType<RadioButton>().ToList();
        var hit = chips.FirstOrDefault(c => (string)c.Tag == tag) ?? chips.FirstOrDefault();
        if (hit != null) hit.IsChecked = true;
    }

    private async void LGameList_Changed(object sender, SelectionChangedEventArgs e)
    {
        _lg = LGameList.SelectedItem as LibGame;
        if (_lg == null) { LDetail.Visibility = Visibility.Collapsed; LEmpty.Visibility = Visibility.Visible; _lp = null; return; }
        LDetail.Visibility = Visibility.Visible;
        LEmpty.Visibility = Visibility.Collapsed;

        var g = _lg;
        if (!_settings.GameProfiles.TryGetValue(g.Key, out var p)) { p = new GameProfile(); _settings.GameProfiles[g.Key] = p; }
        _lLoading = true;
        _lp = p;
        LTitle.Text = g.Name;
        LSub.Text = $"{g.Store} · {g.InstallDir}";
        SetChip(LPriorityPanel, p.Priority);
        SetChip(LThreadPanel, p.ThreadPriority);
        BuildAffinityChips(p.AffinityMask);
        LChkPlan.IsChecked = p.HighPerfPlan;
        LChkGpu.IsChecked = p.GpuHigh;
        LChkFso.IsChecked = p.DisableFso;
        LChkAnrAuto.IsChecked = p.AnrAutoInstall;
        SetChip(LModePanel, p.WinMode);
        SetChip(LResPanel, p.Res);
        SetChip(LHzPanel, p.Hz.ToString());
        SetChip(LStylePanel, p.Style);
        LExtra.Text = p.Extra;
        LHelpers.ItemsSource = null;
        LHelpers.ItemsSource = p.Helpers;
        LSteamBox.Visibility = g.IsSteam ? Visibility.Visible : Visibility.Collapsed;
        LSteamNow.Text = g.IsSteam ? "Opções atuais na Steam: " + (SteamInfo.GetLaunchOptions(g.Id) is { Length: > 0 } cur ? cur : "(nenhuma)") : "";
        LGfxNote.Text = g.IsSteam
            ? "Os argumentos só passam a valer na Steam depois de APLICAR NAS OPÇÕES DA STEAM (a Steam é fechada nessa hora). Depois, o JOGAR abre pela Steam normalmente."
            : g.LaunchUri != null
                ? "Esta loja abre o jogo por um atalho que não aceita argumentos: use as opções de inicialização da própria loja. Desempenho e programas auxiliares funcionam normalmente."
                : "Os argumentos são enviados direto ao .exe quando você clica em JOGAR.";
        LStatus.Text = "";
        _lLoading = false;
        UpdateLauncherPreview();
        RefreshAnrUi(g, p);
        await ShowExeAsync(g, p);
    }

    private async Task ShowExeAsync(LibGame g, GameProfile p)
    {
        string? exe = p.ExePath ?? g.ExePath;
        if (exe == null)
        {
            LExeText.Text = "Procurando o executável…";
            if (!_exeGuess.TryGetValue(g.Key, out exe))
            {
                string dir = g.InstallDir, name = g.Name;
                exe = await Task.Run(() => GameLauncher.FindMainExe(dir, name));
                _exeGuess[g.Key] = exe;
            }
            if (_lg != g) return; // o usuário já trocou de jogo
            LExeText.Text = exe != null ? $"Executável (detectado, confirme): {exe}" : "Executável não identificado. Ele é descoberto ao jogar, ou escolha manualmente.";
        }
        else LExeText.Text = "Executável: " + exe;
    }

    private void SaveProfileFromControls()
    {
        if (_lLoading || _lp == null || LPreview == null) return;
        _lp.Priority = CheckedTag(LPriorityPanel) ?? "normal";
        _lp.ThreadPriority = CheckedTag(LThreadPanel) ?? "normal";
        _lp.AffinityMask = CurrentAffinityMask();
        _lp.HighPerfPlan = LChkPlan.IsChecked == true;
        _lp.GpuHigh = LChkGpu.IsChecked == true;
        _lp.DisableFso = LChkFso.IsChecked == true;
        _lp.WinMode = CheckedTag(LModePanel) ?? "default";
        _lp.Res = CheckedTag(LResPanel) ?? "default";
        _lp.Hz = int.TryParse(CheckedTag(LHzPanel), out int hz) ? hz : 0;
        _lp.Style = CheckedTag(LStylePanel) ?? "source";
        _lp.Extra = LExtra.Text.Trim();
        _lp.AnrAutoInstall = LChkAnrAuto.IsChecked == true;
        try { _settings.Save(); } catch { }
        UpdateLauncherPreview();
    }

    private void LProfile_Changed(object sender, RoutedEventArgs e) => SaveProfileFromControls();
    private void LExtra_Changed(object sender, TextChangedEventArgs e) => SaveProfileFromControls();

    private void UpdateLauncherPreview()
    {
        if (_lp == null || LPreview == null) return;
        string a = GameLauncher.BuildArgs(_lp);
        LPreview.Text = a.Length > 0 ? a : "(nenhum argumento)";
    }

    private void BtnRecommended_Click(object sender, RoutedEventArgs e)
    {
        if (_lp == null) return;
        _lLoading = true;
        SetChip(LPriorityPanel, "high");
        SetChip(LThreadPanel, "above");
        LChkPlan.IsChecked = true;
        LChkGpu.IsChecked = true;
        LChkFso.IsChecked = true;
        _lLoading = false;
        SaveProfileFromControls();
        LStatus.Text = "Perfil para mais FPS ligado: prioridade alta, threads acima do normal, Alto desempenho, GPU dedicada e sem otimizações de tela cheia.";
    }

    // ---------------- Afinidade de CPU ----------------

    /// <summary>Monta um chip por núcleo lógico, com TODOS marcado quando a máscara é 0 (sem restrição).</summary>
    private void BuildAffinityChips(long mask)
    {
        LAffinityPanel.Children.Clear();
        int count = Math.Min(Environment.ProcessorCount, 64);
        if (count <= 0) return;

        long allMask = count >= 64 ? -1L : (1L << count) - 1;
        bool all = mask == 0 || (mask & allMask) == allMask;
        var style = (Style)FindResource("ChipCheck");

        var todos = new CheckBox { Content = "TODOS", Tag = -1, Style = style, IsChecked = all, Margin = new Thickness(0, 0, 12, 6) };
        todos.Click += Affinity_Click;
        LAffinityPanel.Children.Add(todos);

        for (int i = 0; i < count; i++)
        {
            var chip = new CheckBox
            {
                Content = $"CPU {i}",
                Tag = i,
                Style = style,
                IsChecked = all || (mask & (1L << i)) != 0,
            };
            chip.Click += Affinity_Click;
            LAffinityPanel.Children.Add(chip);
        }

        LAffinityNote.Text = all
            ? $"{count} núcleos disponíveis: todos liberados, o Windows decide onde rodar."
            : $"{count} núcleos disponíveis: o jogo vai usar só os marcados.";
    }

    private void Affinity_Click(object sender, RoutedEventArgs e)
    {
        if (_lLoading || _lp == null) return;
        if (sender is not CheckBox chip || chip.Tag is not int tag) return;

        var cpus = LAffinityPanel.Children.OfType<CheckBox>()
            .Where(c => c.Tag is int i && i >= 0).ToList();
        if (cpus.Count == 0) return;
        var todos = LAffinityPanel.Children.OfType<CheckBox>()
            .FirstOrDefault(c => c.Tag is int i && i < 0);

        if (tag < 0)
        {
            // TODOS: liga/desliga os núcleos de uma vez, mas nunca deixa nenhum marcado.
            bool on = chip.IsChecked == true;
            foreach (var c in cpus) c.IsChecked = on;
            if (!on) cpus[0].IsChecked = true;
        }
        else if (cpus.All(c => c.IsChecked != true))
        {
            chip.IsChecked = true; // não deixa desmarcar o último núcleo
        }

        if (todos != null) todos.IsChecked = cpus.All(c => c.IsChecked == true);
        SaveProfileFromControls();
    }

    /// <summary>Lê os chips e devolve a máscara; 0 quando todos os núcleos estão liberados.</summary>
    private long CurrentAffinityMask()
    {
        var cpus = LAffinityPanel.Children.OfType<CheckBox>()
            .Where(c => c.Tag is int i && i >= 0).ToList();
        if (cpus.Count == 0) return 0;

        long mask = 0;
        foreach (var c in cpus)
            if (c.IsChecked == true) mask |= 1L << (int)c.Tag!;

        long all = cpus.Count >= 64 ? -1L : (1L << cpus.Count) - 1;
        return mask == all ? 0 : mask;
    }

    private async void BtnPickExe_Click(object sender, RoutedEventArgs e)
    {
        if (_lg == null || _lp == null) return;
        var dlg = new OpenFileDialog
        {
            Filter = "Programas (*.exe)|*.exe", Title = "Escolha o .exe do jogo",
            InitialDirectory = Directory.Exists(_lg.InstallDir) ? _lg.InstallDir : "",
        };
        if (dlg.ShowDialog(this) != true) return;
        _lp.ExePath = dlg.FileName;
        try { _settings.Save(); } catch { }
        await ShowExeAsync(_lg, _lp);
    }

    // ---------------- Programas auxiliares ----------------

    private void BtnAddHelper_Click(object sender, RoutedEventArgs e)
    {
        if (_lp == null) return;
        var dlg = new OpenFileDialog { Filter = "Programas e scripts|*.exe;*.bat;*.cmd;*.lnk", Title = "Programa para abrir junto com o jogo" };
        if (dlg.ShowDialog(this) != true) return;
        _lp.Helpers.Add(new HelperProgram { Path = dlg.FileName, CloseWithGame = LHelperClose.IsChecked == true });
        try { _settings.Save(); } catch { }
        LHelpers.ItemsSource = null;
        LHelpers.ItemsSource = _lp.Helpers;
    }

    private void BtnRemoveHelper_Click(object sender, RoutedEventArgs e)
    {
        if (_lp == null || ((FrameworkElement)sender).Tag is not HelperProgram h) return;
        _lp.Helpers.Remove(h);
        try { _settings.Save(); } catch { }
        LHelpers.ItemsSource = null;
        LHelpers.ItemsSource = _lp.Helpers;
    }

    // ---------------- Steam: opções de inicialização ----------------

    private async void BtnSteamApply_Click(object sender, RoutedEventArgs e)
    {
        var g = _lg;
        if (g == null || !g.IsSteam || _lp == null) return;
        string opts = GameLauncher.BuildArgs(_lp);
        BtnSteamApply.IsEnabled = false;
        try
        {
            if (SteamInfo.IsRunning)
            {
                var ask = MessageBox.Show(this,
                    "A Steam precisa ser fechada para gravar as opções de inicialização (senão ela as sobrescreve ao sair).\n\n" +
                    "Fechar a Steam agora? Jogos abertos serão encerrados. Feito um backup do arquivo antes de alterar.",
                    "Gui_Tech JOGOS · Steam", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ask != MessageBoxResult.Yes) return;
                LStatus.Text = "Fechando a Steam…";
                if (!await SteamInfo.ShutdownAsync()) { LStatus.Text = "A Steam não fechou. Feche-a manualmente e tente de novo."; return; }
            }
            string? err = await Task.Run(() => SteamInfo.SetLaunchOptions(g.Id, opts));
            LStatus.Text = err ?? (opts.Length > 0 ? $"Opções gravadas na Steam: {opts}. Clique em JOGAR (a Steam abre sozinha)." : "Opções da Steam limpas para este jogo.");
            LSteamNow.Text = "Opções atuais na Steam: " + (SteamInfo.GetLaunchOptions(g.Id) is { Length: > 0 } cur ? cur : "(nenhuma)");
        }
        // Evento async void sem catch derrubava o programa inteiro (ex.: arquivo da Steam travado).
        catch (Exception ex) { LStatus.Text = "Não foi possível gravar as opções na Steam: " + ex.Message; }
        finally { BtnSteamApply.IsEnabled = true; }
    }

    // ---------------- Jogar ----------------

    private async void BtnPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_launchCts != null) { _launchCts.Cancel(); return; }
        var g = _lg;
        var p = _lp;
        if (g == null || p == null) return;

        _launchCts = new CancellationTokenSource();
        BtnPlay.Content = "Parar acompanhamento";
        try
        {
            await GameLauncher.RunAsync(g, p,
                t => Dispatcher.BeginInvoke(new Action(() => LStatus.Text = t)),
                exe => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!string.Equals(p.ExePath, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        p.ExePath = exe;
                        try { _settings.Save(); } catch { }
                        if (_lg == g) LExeText.Text = "Executável: " + exe;
                    }
                })),
                _launchCts.Token);
        }
        catch (OperationCanceledException) { LStatus.Text = "Acompanhamento cancelado."; }
        catch (Exception ex) { LStatus.Text = "Não foi possível iniciar o jogo: " + ex.Message; }
        finally
        {
            _launchCts?.Dispose();
            _launchCts = null;
            BtnPlay.Content = "Jogar";
        }
    }
}
