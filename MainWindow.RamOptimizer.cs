using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GuiTech;

/// <summary>Integração WPF da página RAM OPTIMIZER. As regras ficam nos serviços D1–D3.</summary>
public partial class MainWindow
{
    private RamOptimizerPageController? _ramPage;
    private DispatcherTimer? _ramUiTimer;
    private bool _ramPageActive;
    private bool _ramProfileUpdating;
    private int _ramUiTicks;

    private RamOptimizerPageController RamPage => _ramPage ??= new RamOptimizerPageController(
        new WindowsRamMemorySource(),
        new WindowsRamProcessInventory(),
        new WindowsRamStartupInventory(),
        new WindowsRamRegistry(),
        new RamJsonStateStore(RamJsonStateStore.DefaultFilePath),
        new SystemRamClock());

    private async void EnterRamOptimizerPage()
    {
        if (_ramPageActive) return;
        _ramPageActive = true;
        RamPageStatus.Text = "Coletando informações em segundo plano…";
        try
        {
            await RamPage.EnterAsync();
        }
        catch (Exception ex)
        {
            RamLastResult.Text = ex.Message;
        }
        if (!_ramPageActive) return;
        UpdateRamOptimizerPage();
        EnsureRamTimer().Start();
    }

    private void LeaveRamOptimizerPage()
    {
        _ramPageActive = false;
        _ramUiTimer?.Stop();
        _ramPage?.Leave();
    }

    private void ShutdownRamOptimizer()
    {
        LeaveRamOptimizerPage();
        _ramPage?.Dispose();
    }

    private DispatcherTimer EnsureRamTimer()
    {
        if (_ramUiTimer != null) return _ramUiTimer;
        _ramUiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _ramUiTimer.Tick += RamUiTimer_Tick;
        return _ramUiTimer;
    }

    private async void RamUiTimer_Tick(object? sender, EventArgs e)
    {
        if (!_ramPageActive) return;
        _ramUiTicks++;
        await RamPage.RefreshMetricsAsync();
        if (_ramUiTicks % 3 == 0) await RamPage.RefreshProcessesAsync(); // 15 s, não a cada frame
        if (_ramPageActive) UpdateRamOptimizerPage();
    }

    private async void RamRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!_ramPageActive) return;
        RamPageStatus.Text = "Atualizando leituras…";
        await RamPage.RefreshAllAsync();
        if (_ramPageActive) UpdateRamOptimizerPage();
    }

    private void RamApplyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (!_ramPageActive) return;
        var profile = RamPage.SelectedProfile;
        string perfil;
        RamPageStatus.Text = "Aplicando perfil…";
        try
        {
            RamPage.SelectProfile(profile);
            perfil = RamProfiles.GetPolicy(profile).Title;
            RamLastResult.Text = $"Perfil {perfil} aplicado. O efeito ocorre ao reiniciar o computador.";
        }
        catch (Exception ex)
        {
            RamLastResult.Text = ex.Message;
            RamPageStatus.Text = "Falha ao aplicar perfil.";
            UpdateRamOptimizerPage();
            return;
        }
        UpdateRamOptimizerPage();
        RamPageStatus.Text = $"Perfil {perfil} aplicado · efeito após reiniciar o PC.";
    }

    private async void RamRevert_Click(object sender, RoutedEventArgs e)
    {
        if (!_ramPageActive) return;
        var answer = MessageBox.Show(this,
            "Reverter todas as alterações do perfil de RAM?\n\n" +
            "Isso restaurará as entradas de inicialização que foram desativadas pelo RAM Optimizer. " +
            "Nenhum programa será encerrado agora; o efeito vale para o próximo logon/reinicialização.",
            "RAM OPTIMIZER · Confirmar reversão",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        RamPageStatus.Text = "Revertendo alterações…";
        try
        {
            var result = await RamPage.RestoreAllChangesAsync(true);
            RamLastResult.Text = result.Message;
            RamPageStatus.Text = result.Message;
        }
        catch (Exception ex)
        {
            RamLastResult.Text = ex.Message;
            RamPageStatus.Text = "Falha ao reverter alterações.";
        }
        UpdateRamOptimizerPage();
    }

    private void RamProfile_Checked(object sender, RoutedEventArgs e)
    {
        if (_ramProfileUpdating || !_ramPageActive || sender is not RadioButton { Tag: string tag }) return;
        var profile = tag switch
        {
            "4" => RamProfileKind.Essential4,
            "8" => RamProfileKind.Balanced8,
            "16" => RamProfileKind.Performance16,
            _ => throw new InvalidOperationException("Perfil desconhecido."),
        };
        try { RamPage.SelectProfile(profile); }
        catch (Exception ex) { RamLastResult.Text = ex.Message; }
        UpdateRamOptimizerPage();
    }

    private void RamProcessSort_Click(object sender, RoutedEventArgs e)
    {
        RamPage.SetProcessSort(!RamPage.ProcessSortDescending);
        UpdateRamOptimizerPage();
    }

    private void RamStartupSelect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: RamStartupDisplayItem item }) return;
        RamPage.SelectStartupItem(item.Model);
        UpdateRamOptimizerPage();
    }

    private async void RamPreview_Click(object sender, RoutedEventArgs e)
    {
        RamStartupPreview preview;
        try { preview = RamPage.CreateSelectedPreview(); }
        catch (Exception ex)
        {
            RamLastResult.Text = ex.Message;
            return;
        }

        string origin = RamPage.SelectedStartupItem?.Detail ?? "";
        var answer = MessageBox.Show(this,
            $"Aplicativo: {preview.DisplayName}\n" +
            $"Origem: {origin}\n\n" +
            "Estado atual: habilitado na inicialização.\n" +
            "Estado esperado: desativado na inicialização.\n\n" +
            "O programa continuará instalado e nenhum processo será encerrado agora. " +
            "A alteração vale para a próxima entrada no Windows ou reinicialização. " +
            "Um backup e um diário serão confirmados antes da escrita.\n\n" +
            "Deseja desativar somente esta entrada?",
            "RAM OPTIMIZER · Confirmar desativação",
            MessageBoxButton.YesNo, MessageBoxImage.Question);

        var result = await RamPage.ConfirmPreviewAsync(answer == MessageBoxResult.Yes);
        RamLastResult.Text = result.Message;
        if (_ramPageActive) UpdateRamOptimizerPage();
    }

    private async void RamRestore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string changeId }) return;
        var change = RamPage.State.Changes.FirstOrDefault(c => c.Id == changeId);
        string name = change?.Identity.Source?.ValueName ?? change?.Identity.StartupFilePath ?? "entrada selecionada";
        var answer = MessageBox.Show(this,
            $"Restaurar somente \"{name}\"?\n\n" +
            "A restauração será recusada se o valor tiver sido alterado externamente. " +
            "Nenhum outro aplicativo ou configuração será modificado.",
            "RAM OPTIMIZER · Confirmar restauração",
            MessageBoxButton.YesNo, MessageBoxImage.Question);

        var result = await RamPage.RestoreChangeAsync(changeId, answer == MessageBoxResult.Yes);
        RamLastResult.Text = result.Message;
        if (_ramPageActive) UpdateRamOptimizerPage();
    }

    private void UpdateRamOptimizerPage()
    {
        if (_ramPage == null) return;
        var page = _ramPage;
        var metrics = page.Metrics;

        RamInstalledText.Text = RamMetricText.GiB(metrics?.InstalledBytes);
        RamUsableText.Text = RamMetricText.GiB(metrics?.UsableBytes);
        RamInUseText.Text = RamMetricText.GiB(metrics?.InUseBytes);
        RamAvailableText.Text = RamMetricText.GiB(metrics?.AvailableBytes);
        RamPercentText.Text = RamMetricText.Percent(metrics?.UtilizationPercent);
        RamCommitText.Text = RamMetricText.GiB(metrics?.CommittedBytes);
        RamCommitLimitText.Text = RamMetricText.GiB(metrics?.CommitLimitBytes);
        RamProcessCountText.Text = metrics?.ProcessCount?.ToString("N0") ?? "Indisponível";
        RamUsageBar.ScaleX = metrics?.UtilizationPercent is double percent ? Math.Clamp(percent / 100.0, 0, 1) : 0;

        RamRecommendedText.Text = page.RecommendedProfile is { } recommended
            ? RamProfiles.GetPolicy(recommended).Title : "Indisponível";
        RamSelectedProfileText.Text = RamProfiles.GetPolicy(page.SelectedProfile).Title;
        RamAppliedProfileText.Text = page.State.AppliedProfile is { } applied
            ? RamProfiles.GetPolicy(applied).Title : "Nenhum perfil aplicado";
        RamProfileDescription.Text = RamProfiles.GetPolicy(page.SelectedProfile).Summary + " " +
                                     RamProfiles.GetPolicy(page.SelectedProfile).ReviewGuidance;

        _ramProfileUpdating = true;
        RamProfile4.IsChecked = page.SelectedProfile == RamProfileKind.Essential4;
        RamProfile8.IsChecked = page.SelectedProfile == RamProfileKind.Balanced8;
        RamProfile16.IsChecked = page.SelectedProfile == RamProfileKind.Performance16;
        _ramProfileUpdating = false;

        RamProcessList.ItemsSource = page.Processes.Select(p => new RamProcessDisplay(p)).ToList();
        RamProcessSortButton.Content = page.ProcessSortDescending
            ? "Ordenar: maior working set" : "Ordenar: menor working set";
        RamProcessEmpty.Text = page.Processes.Count == 0 ? "Nenhum dado de processo disponível nesta amostra." : "";

        RamStartupList.ItemsSource = page.StartupGroups
            .Select(g => new RamStartupGroupDisplay(g.Name, g.Items.Select(i => new RamStartupDisplayItem(i)).ToList()))
            .ToList();
        RamStartupEmpty.Text = page.StartupGroups.Count == 0 ? "Nenhuma entrada disponível para exibição." : "";
        RamSelectedStartupText.Text = page.SelectedStartupItem == null
            ? "Nenhum aplicativo selecionado. Selecione apenas uma entrada marcada como gerenciável."
            : $"Selecionado: {page.SelectedStartupItem.DisplayName} · {page.SelectedStartupItem.Detail}";
        RamPreviewButton.IsEnabled = page.CanPreviewSelected;

        RamChangesList.ItemsSource = page.State.Changes.Select(c => new RamChangeDisplay(c)).ToList();
        RamChangesEmpty.Text = page.State.Changes.Count == 0 ? "Nenhuma alteração aguardando restauração." : "";
        RamHistoryList.ItemsSource = page.History.Take(30).Select(h => new RamHistoryDisplay(h)).ToList();
        RamHistoryEmpty.Text = page.History.Count == 0 ? "Nenhuma operação registrada." : "";

        RamStateText.Text = "Situação: " + RamStatusText(page.State.Status) +
                            (page.State.RestartPending ? " · efeito no próximo logon/reinicialização" : "");
        RamPageStatus.Text = page.Error ?? page.Notice ?? $"Leituras atualizadas às {DateTime.Now:HH:mm:ss} · sem otimização automática";
        if (!string.IsNullOrWhiteSpace(page.LastOperationMessage)) RamLastResult.Text = page.LastOperationMessage;
    }

    private static string RamStatusText(RamOptimizerStatus status) => status switch
    {
        RamOptimizerStatus.NotApplied => "não aplicado",
        RamOptimizerStatus.Applied => "aplicado",
        RamOptimizerStatus.Partial => "aplicação parcial",
        RamOptimizerStatus.Error => "erro ou conflito",
        RamOptimizerStatus.RestartPending => "reinicialização pendente",
        RamOptimizerStatus.Restored => "restaurado",
        _ => "desconhecido",
    };
}

public sealed record RamProcessDisplay(RamProcessMemoryInfo Model)
{
    public string Name => Model.ProcessName;
    public int Pid => Model.ProcessId;
    public string WorkingSet => Model.WorkingSetBytes is not { } bytes ? "Indisponível" :
        bytes >= RamMetricsCalculator.BytesPerGiB ? RamMetricText.GiB(bytes) : RamMetricText.MiB(bytes);
    public string Path => string.IsNullOrWhiteSpace(Model.ExecutablePath) ? "Caminho indisponível" : Model.ExecutablePath!;
}

public sealed record RamStartupGroupDisplay(string Name, IReadOnlyList<RamStartupDisplayItem> Items);

public sealed record RamStartupDisplayItem(RamStartupItem Model)
{
    public string Name => Model.DisplayName;
    public string Source => Model.Detail;
    public string Command => string.IsNullOrWhiteSpace(Model.Command) ? "Comando/destino indisponível" : Model.Command;
    public string State => Model.Status switch
    {
        RamStartupItemStatus.Manageable => "Gerenciável",
        RamStartupItemStatus.ReadOnly => "Somente leitura",
        RamStartupItemStatus.AlreadyDisabled => "Desativado",
        RamStartupItemStatus.Unknown => "Estado desconhecido",
        RamStartupItemStatus.InvalidData => "Dados inválidos",
        RamStartupItemStatus.AccessDenied => "Acesso negado",
        RamStartupItemStatus.Ambiguous => "Identidade ambígua",
        RamStartupItemStatus.ExternalConflict => "Conflito externo",
        _ => "Estado desconhecido",
    };
    public string Management => Model.Eligible ? "Pode ser selecionado individualmente" :
        Model.IneligibilityReason ?? "Somente para consulta";
    public bool CanSelect => Model.Eligible;
}

public sealed record RamChangeDisplay(RamStartupChange Model)
{
    public string Name => Model.Identity.Source?.ValueName ?? Model.Identity.StartupFilePath ?? "Entrada";
    public string ChangeId => Model.Id;
    public string Date => (Model.AppliedAtUtc ?? Model.VerifiedAtUtc)?.LocalDateTime.ToString("dd/MM/yyyy HH:mm") ?? "Data indisponível";
    public string State => Model.Status switch
    {
        RamChangeStatus.Applied => "Desativação verificada",
        RamChangeStatus.ExternalConflict => "Conflito externo",
        RamChangeStatus.Uncertain => "Estado incerto",
        RamChangeStatus.Failed => "Falha",
        _ => Model.Status.ToString(),
    };
    public string Detail => Model.Error ?? "Restauração permitida somente se o valor continuar igual ao aplicado.";
}

public sealed record RamHistoryDisplay(RamOperationRecord Model)
{
    public string Application => Model.Items.FirstOrDefault()?.Identity.Source?.ValueName ??
                                 Model.Items.FirstOrDefault()?.Identity.StartupFilePath ?? "Operação do RAM Optimizer";
    public string Date => (Model.CompletedAtUtc ?? Model.StartedAtUtc).LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss");
    public string Operation => Model.Kind switch
    {
        RamOperationKind.ApplyProfile => "Desativação individual",
        RamOperationKind.Restore => "Restauração individual",
        RamOperationKind.Rollback => "Rollback",
        RamOperationKind.VerifyAfterBoot => "Verificação após reinicialização",
        _ => Model.Kind.ToString(),
    };
    public string Result => Model.Status switch
    {
        RamOperationStatus.Succeeded => "Aplicado e verificado",
        RamOperationStatus.Restored => "Restaurado",
        RamOperationStatus.Partial => "Parcial",
        RamOperationStatus.Failed => "Falha",
        RamOperationStatus.Uncertain => "Estado incerto",
        RamOperationStatus.InProgress => "Em andamento",
        _ => Model.Status.ToString(),
    };
    public string Detail => Model.Error ?? "Sem erro registrado.";
}
