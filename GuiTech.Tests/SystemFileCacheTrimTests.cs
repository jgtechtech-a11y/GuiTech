using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// M3: o trim do cache de arquivos do sistema captura o erro de cada chamada na hora certa,
/// sempre tenta restaurar o tamanho padrão e só anuncia limpeza com shrink+restore comprovados.
/// Tudo com fakes — nenhum teste toca o cache real do Windows.
/// </summary>
public sealed class SystemFileCacheTrimTests
{
    private sealed class FakeSetSize
    {
        public readonly List<(long, long)> Calls = new();
        public int LastErrorValue;
        public Func<long, long, bool> Behavior = (_, _) => true;

        public bool Set(long min, long max)
        {
            Calls.Add((min, max));
            return Behavior(min, max);
        }

        public int LastError() => LastErrorValue;
        public static string Describe(int code) => $"erro-{code}";
    }

    [Fact]
    public void Sucesso_nas_duas_fases_limpa_sem_erro()
    {
        var fake = new FakeSetSize();

        var result = Optimizer.RunFileCacheTrim(fake.Set, fake.LastError, FakeSetSize.Describe);

        Assert.True(result.Trimmed);
        Assert.True(result.Restored);
        Assert.Null(result.Error);
        Assert.Equal(new[] { (1024L * 1024, 1024L * 1024), (-1L, -1L) }, fake.Calls);
    }

    [Fact]
    public void Falha_no_shrink_usa_o_erro_da_primeira_chamada_e_ainda_restaura()
    {
        var fake = new FakeSetSize();
        int call = 0;
        fake.Behavior = (_, _) =>
        {
            call++;
            if (call == 1) { fake.LastErrorValue = 5; return false; }
            fake.LastErrorValue = 0; // restore OK: o erro relatado tem de ser o do shrink (5)
            return true;
        };

        var result = Optimizer.RunFileCacheTrim(fake.Set, fake.LastError, FakeSetSize.Describe);

        Assert.False(result.Trimmed);
        Assert.True(result.Restored);
        Assert.Contains("reduzir o cache: erro-5", result.Error);
        Assert.Equal(2, fake.Calls.Count); // restore tentado mesmo com shrink falho
    }

    [Fact]
    public void Falha_no_restore_e_reportada_e_nao_declara_limpeza()
    {
        var fake = new FakeSetSize();
        int call = 0;
        fake.Behavior = (_, _) =>
        {
            call++;
            if (call == 2) { fake.LastErrorValue = 87; return false; }
            return true;
        };

        var result = Optimizer.RunFileCacheTrim(fake.Set, fake.LastError, FakeSetSize.Describe);

        Assert.True(result.Trimmed);
        Assert.False(result.Restored);
        Assert.Contains("restaurar o tamanho do cache: erro-87", result.Error);
        Assert.Contains("continua limitado a 1 MiB", result.Error);
    }

    [Fact]
    public void Excecao_no_shrink_ainda_tenta_restaurar()
    {
        var fake = new FakeSetSize();
        int call = 0;
        fake.Behavior = (_, _) =>
        {
            call++;
            if (call == 1) throw new InvalidOperationException("falha simulada no shrink");
            return true;
        };

        var result = Optimizer.RunFileCacheTrim(fake.Set, fake.LastError, FakeSetSize.Describe);

        Assert.False(result.Trimmed);
        Assert.True(result.Restored);
        Assert.Contains("falha simulada no shrink", result.Error);
        Assert.Equal(2, fake.Calls.Count);
    }

    [Fact]
    public void Excecao_no_restore_e_reportada()
    {
        var fake = new FakeSetSize();
        int call = 0;
        fake.Behavior = (_, _) =>
        {
            call++;
            if (call == 2) throw new InvalidOperationException("falha simulada no restore");
            return true;
        };

        var result = Optimizer.RunFileCacheTrim(fake.Set, fake.LastError, FakeSetSize.Describe);

        Assert.True(result.Trimmed);
        Assert.False(result.Restored);
        Assert.Contains("falha simulada no restore", result.Error);
    }

    [Fact]
    public void Falha_nas_duas_fases_acumula_os_dois_erros()
    {
        var fake = new FakeSetSize();
        int call = 0;
        fake.Behavior = (_, _) =>
        {
            call++;
            fake.LastErrorValue = call; // 1 no shrink, 2 no restore
            return false;
        };

        var result = Optimizer.RunFileCacheTrim(fake.Set, fake.LastError, FakeSetSize.Describe);

        Assert.False(result.Trimmed);
        Assert.False(result.Restored);
        Assert.Contains("reduzir o cache: erro-1", result.Error);
        Assert.Contains("restaurar o tamanho do cache: erro-2", result.Error);
    }
}
