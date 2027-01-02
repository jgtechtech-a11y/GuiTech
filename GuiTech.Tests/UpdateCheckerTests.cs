using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Parsing de tags de release e comparação com a versão do executável.</summary>
public class UpdateCheckerTests
{
    [Theory]
    [InlineData("v0.25.11", "0.25.11")]
    [InlineData("0.25.11", "0.25.11")]
    [InlineData("V0.25.11", "0.25.11")]
    [InlineData("0.25.11-beta1", "0.25.11")]
    [InlineData("v1.0.0", "1.0.0")]
    public void Tags_validas_sao_parseadas(string tag, string esperado)
    {
        Assert.True(UpdateChecker.TryParseVersion(tag, out var v));
        Assert.Equal(new Version(esperado), v);
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("")]
    [InlineData("abc")]
    public void Tags_invalidas_falham_sem_excecao(string tag)
    {
        Assert.False(UpdateChecker.TryParseVersion(tag, out var v));
        Assert.Equal(new Version(0, 0), v);
    }

    [Fact]
    public void Versao_atual_do_executavel_esta_definida()
    {
        Assert.True(UpdateChecker.Current > new Version(0, 0, 0));
    }

    [Fact]
    public void Feed_atom_da_release_mais_recente_e_lido_sem_API()
    {
        const string atom = """
            <?xml version="1.0" encoding="UTF-8"?>
            <feed xmlns="http://www.w3.org/2005/Atom">
              <entry>
                <id>tag:github.com,2008:Repository/1460770918/v0.25.19.19</id>
                <link rel="alternate" type="text/html" href="https://github.com/jgtechtech-a11y/GuiTech/releases/tag/v0.25.19.19"/>
                <title>Gui_Tech v0.25.19.19</title>
                <content type="html">&lt;h2&gt;Novidades da v0.25.19.19&lt;/h2&gt;&lt;p&gt;Frame Generation &amp;amp; ANR&lt;/p&gt;</content>
              </entry>
            </feed>
            """;

        var r = UpdateChecker.ParseAtom(atom);
        Assert.NotNull(r);
        Assert.Equal("v0.25.19.19", r!.Value.Tag);
        Assert.Equal("https://github.com/jgtechtech-a11y/GuiTech/releases/tag/v0.25.19.19", r.Value.Url);
        Assert.Contains("Frame Generation & ANR", r.Value.Notes);
        Assert.DoesNotContain("<", r.Value.Notes);
    }

    [Fact]
    public void Feed_atom_sem_entradas_ou_invalido_devolve_nulo()
    {
        Assert.Null(UpdateChecker.ParseAtom("<feed xmlns=\"http://www.w3.org/2005/Atom\"/>"));
        Assert.Null(UpdateChecker.ParseAtom(""));
    }
}
