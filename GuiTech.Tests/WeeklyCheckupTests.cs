using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Revisão semanal: o carimbo final relê as configurações do disco (nada do que a interface
/// salvou durante a revisão se perde) e desligar a tarefa só reporta sucesso com confirmação.
/// </summary>
public sealed class WeeklyCheckupTests : IDisposable
{
    public void Dispose() => WeeklyCheckup.SchtasksOverrideForTests = null;

    [Fact]
    public void Carimbo_da_revisao_preserva_alteracao_feita_durante_a_revisao()
    {
        // Snapshot carregado no início da revisão (seria este, com a escrita antiga).
        var initialSnapshot = new AppSettings();

        // Durante a revisão, a interface salvou um backup de tweak e removeu um item de startup.
        var duringReview = new AppSettings();
        duringReview.TweakBackup["power"] = "381b4222-f694-41f0-9685-ff5bb260df2e";
        duringReview.StartupRemoved.Add(new StartupBackup { Name = "AppDuranteRevisao", Kind = "Folder" });

        AppSettings? saved = null;
        WeeklyCheckup.PersistReviewStamp(() => duringReview, s => saved = s);

        Assert.Same(duringReview, saved); // salvou o objeto relido, não o snapshot inicial
        Assert.NotSame(initialSnapshot, saved);
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", saved!.TweakBackup["power"]);
        Assert.Contains(saved.StartupRemoved, b => b.Name == "AppDuranteRevisao");
        Assert.NotNull(saved!.WeeklyReviewLast);
        Assert.True((DateTime.Now - saved.WeeklyReviewLast.Value).TotalMinutes < 1);
    }

    [Fact]
    public void Desligar_retorna_verdadeiro_quando_o_schtasks_confirma()
    {
        WeeklyCheckup.SchtasksOverrideForTests = _ => 0;
        Assert.True(WeeklyCheckup.SetEnabled(false));
    }

    [Fact]
    public void Desligar_retorna_falso_quando_o_schtasks_recusa()
    {
        WeeklyCheckup.SchtasksOverrideForTests = _ => 1;
        Assert.False(WeeklyCheckup.SetEnabled(false));
    }

    [Fact]
    public void Desligar_retorna_falso_quando_o_executavel_falha()
    {
        WeeklyCheckup.SchtasksOverrideForTests = _ => throw new InvalidOperationException("schtasks não encontrado");
        Assert.False(WeeklyCheckup.SetEnabled(false));
    }
}
