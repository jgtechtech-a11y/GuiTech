using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Encerramento do stress: cancelar é imediato, mas só pode ser anunciado como parado quando
/// todos os workers realmente terminaram. Prazo zero exercita o caminho "ainda rodando" sem
/// precisar de um worker travado de verdade.
/// </summary>
public sealed class StressTesterTests
{
    [Fact]
    public void Stop_com_prazo_zero_nao_declara_encerramento_com_workers_vivos()
    {
        var stress = new StressTester();
        try
        {
            stress.Start(cpu: true, ram: false);
            Assert.True(stress.Running);

            bool stopped = stress.Stop(TimeSpan.Zero);

            Assert.False(stopped);
            Assert.True(stress.Running); // continua registrado para a próxima tentativa
        }
        finally
        {
            // Encerra de verdade para não vazar carga para os outros testes.
            Assert.True(stress.Stop(TimeSpan.FromSeconds(15)));
        }
        Assert.False(stress.Running);
    }

    [Fact]
    public void Cancel_seguido_de_Stop_encerra_e_devole_true()
    {
        var stress = new StressTester();
        stress.Start(cpu: true, ram: false);
        Assert.True(stress.Running);

        stress.Cancel(); // não bloqueia: só sinaliza
        bool stopped = stress.Stop(TimeSpan.FromSeconds(15));

        Assert.True(stopped);
        Assert.False(stress.Running);
    }

    [Fact]
    public void Stop_sem_teste_rodando_retorna_true()
    {
        var stress = new StressTester();
        Assert.True(stress.Stop());
        Assert.True(stress.Stop(TimeSpan.Zero));
        Assert.False(stress.Running);
    }

    [Fact]
    public void Stop_duplo_e_idempotente()
    {
        var stress = new StressTester();
        try
        {
            stress.Start(cpu: true, ram: false);
            Assert.True(stress.Stop(TimeSpan.FromSeconds(15)));
            Assert.True(stress.Stop(TimeSpan.FromSeconds(15)));
        }
        finally { stress.Stop(TimeSpan.FromSeconds(15)); }
        Assert.False(stress.Running);
    }
}
