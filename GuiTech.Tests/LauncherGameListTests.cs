using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// M13: adicionar jogo manual persiste com rollback — falha de gravação não deixa entrada
/// fantasma na memória nem anuncia sucesso.
/// </summary>
public sealed class LauncherGameListTests
{
    [Fact]
    public void Adiciona_e_persiste()
    {
        var settings = new AppSettings();
        bool saved = false;

        var (added, error) = LauncherGameList.TryAddCustomGame(settings, @"C:\Jogos\meu-jogo.exe", _ => saved = true);

        Assert.True(added);
        Assert.Null(error);
        Assert.True(saved);
        var entry = Assert.Single(settings.CustomGames);
        Assert.Equal("meu-jogo", entry.Name);
        Assert.Equal(@"C:\Jogos\meu-jogo.exe", entry.Exe);
    }

    [Fact]
    public void Duplicado_nao_adiciona_nem_salva()
    {
        var settings = new AppSettings();
        settings.CustomGames.Add(new CustomGame { Name = "x", Exe = @"c:\jogos\MEU-JOGO.exe" });
        bool saved = false;

        var (added, error) = LauncherGameList.TryAddCustomGame(settings, @"C:\Jogos\meu-jogo.exe", _ => saved = true);

        Assert.False(added);
        Assert.Null(error);
        Assert.False(saved);
        Assert.Single(settings.CustomGames);
    }

    [Fact]
    public void Falha_ao_salvar_desfaz_a_entrada_e_retorna_o_erro()
    {
        var settings = new AppSettings();

        var (added, error) = LauncherGameList.TryAddCustomGame(
            settings, @"C:\Jogos\meu-jogo.exe", _ => throw new IOException("disco cheio (simulado)"));

        Assert.False(added);
        Assert.Contains("disco cheio", error);
        Assert.Empty(settings.CustomGames); // estado anterior preservado, sem fantasma
    }
}
