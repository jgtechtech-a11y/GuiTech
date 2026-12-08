using System.Diagnostics;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Identidade dos processos no fechamento. Só leitura do próprio processo de teste:
/// nenhum processo é encerrado aqui.
/// </summary>
public class OptimizerTests
{
    private static ProcessTarget CurrentTarget(Process p) =>
        new(p.Id, p.StartTime, p.MainModule!.FileName!, p.SessionId);

    [Fact]
    public void Mesmo_processo_e_reconhecido()
    {
        using var p = Process.GetCurrentProcess();
        Assert.True(Optimizer.Matches(p, CurrentTarget(p)));
    }

    [Fact]
    public void Hora_de_inicio_diferente_nao_e_o_mesmo_processo()
    {
        using var p = Process.GetCurrentProcess();
        var alvo = CurrentTarget(p) with { StartTime = p.StartTime.AddSeconds(-30) };
        Assert.False(Optimizer.Matches(p, alvo));
    }

    [Fact]
    public void Outra_sessao_nao_e_fechada()
    {
        using var p = Process.GetCurrentProcess();
        var alvo = CurrentTarget(p) with { SessionId = p.SessionId + 1 };
        Assert.False(Optimizer.Matches(p, alvo));
    }

    [Fact]
    public void Executavel_diferente_nao_confirma_identidade()
    {
        using var p = Process.GetCurrentProcess();
        var alvo = CurrentTarget(p) with { Path = @"C:\outro\programa.exe" };
        Assert.False(Optimizer.Matches(p, alvo));
    }

    [Fact]
    public void Sem_alvos_identificados_nada_e_encerrado()
    {
        // Sem identidade validada o fechamento não pode sair procurando processos pelo nome.
        var app = new BackgroundApp { ProcessName = "nao-existe-guitech-teste", Title = "Fantasma" };
        var result = Optimizer.CloseApps(new[] { app });

        Assert.Empty(result.NotClosed);
        Assert.Contains("Fantasma", result.Closed);
    }

    [Fact]
    public void Alvo_substituido_nao_e_tocado()
    {
        using var p = Process.GetCurrentProcess();
        // Simula um PID reutilizado: mesma identidade, mas com hora de início diferente.
        var alvo = CurrentTarget(p) with { StartTime = p.StartTime.AddMinutes(-5) };
        var app = new BackgroundApp { ProcessName = p.ProcessName, Title = "Teste", Targets = new[] { alvo } };

        var result = Optimizer.CloseApps(new[] { app });

        Assert.False(p.HasExited); // o processo atual não pode ter sido encerrado
        Assert.Empty(result.NotClosed);
    }
}
