using System.Diagnostics;
using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Proteção contra reparse points na limpeza, em pastas temporárias descartáveis.
/// Nenhuma pasta real do Windows é analisada ou apagada aqui.
/// </summary>
public class SystemCleanerTests : IDisposable
{
    private readonly string _root;
    private readonly string _outside;

    public SystemCleanerTests()
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "gt-clean-" + Guid.NewGuid().ToString("N"));
        _root = Path.Combine(baseDir, "autorizado");
        _outside = Path.Combine(baseDir, "fora");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        // Remove primeiro os links (sem recursão), para nunca apagar nada do alvo deles.
        foreach (var link in Directory.GetDirectories(_root))
            if ((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0)
                try { Directory.Delete(link); } catch { }
        try { Directory.Delete(Path.GetDirectoryName(_root)!, true); } catch { }
    }

    private string MakeJunction(string target)
    {
        string link = Path.Combine(_root, "atalho");
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.WaitForExit(10_000);
        Assert.True(Directory.Exists(link), "não foi possível criar a junction de teste");
        return link;
    }

    [Fact]
    public void Pastas_vazias_fora_da_raiz_nao_entram_por_junction()
    {
        Directory.CreateDirectory(Path.Combine(_root, "vazia-local"));
        Directory.CreateDirectory(Path.Combine(_outside, "vazia-fora"));
        string link = MakeJunction(_outside);

        var vazias = SystemCleaner.EmptyDirectories(_root);

        Assert.Contains(Path.Combine(_root, "vazia-local"), vazias);
        Assert.DoesNotContain(link, vazias);
        Assert.DoesNotContain(vazias, d => d.StartsWith(_outside, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Medicao_nao_conta_arquivos_do_lado_de_fora_da_junction()
    {
        File.WriteAllText(Path.Combine(_root, "local.tmp"), new string('x', 100));
        File.WriteAllText(Path.Combine(_outside, "externo.tmp"), new string('x', 5000));
        MakeJunction(_outside);

        var alvo = new CleanTarget { Key = "teste", Name = "Teste", Folders = new[] { _root } };
        SystemCleaner.Scan(new[] { alvo });

        Assert.Equal(1, alvo.Files);
        Assert.Equal(100, alvo.Bytes);
    }

    [Fact]
    public void Raiz_inexistente_devolve_lista_vazia()
    {
        Assert.Empty(SystemCleaner.EmptyDirectories(Path.Combine(_root, "nao-existe")));
    }
}
