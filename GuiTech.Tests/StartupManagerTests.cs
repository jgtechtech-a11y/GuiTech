using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// "Arquivo não existe" é o que autoriza a revisão semanal a oferecer a remoção da entrada.
/// Um falso positivo apagaria o programa do usuário, então só vale quando dá para confirmar.
/// </summary>
public sealed class StartupManagerTests
{
    [Fact]
    public void Executavel_presente_nao_e_ausente()
    {
        string file = Path.Combine(Path.GetTempPath(), $"guitech-startup-{Guid.NewGuid():N}.exe");
        File.WriteAllText(file, "");
        try
        {
            Assert.False(StartupManager.IsMissing(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Executavel_inexistente_com_unidade_presente_e_ausente()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"guitech-startup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            Assert.True(StartupManager.IsMissing(Path.Combine(folder, "sumiu.exe")));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Caminho_vazio_ou_de_rede_nao_e_julgado()
    {
        Assert.False(StartupManager.IsMissing(null));
        Assert.False(StartupManager.IsMissing("   "));
        // UNC pode estar fora do ar agora e voltar depois: não é "quebrado".
        Assert.False(StartupManager.IsMissing(@"\\servidor-inexistente-guitech\pasta\programa.exe"));
    }
}
