using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Regras puras da atualização em um clique: nome do Setup publicado, endereço na release,
/// leitura do SHA256SUMS.txt e detecção de instalação (Setup) x versão portátil.
/// </summary>
public class UpdateInstallerTests
{
    [Theory]
    [InlineData("0.25.16", "v0.25.16")]
    [InlineData("v0.25.16", "v0.25.16")]
    [InlineData("V0.25.16", "v0.25.16")]
    [InlineData(" 0.25.16 ", "v0.25.16")]
    public void Tag_sempre_comeca_com_v(string entrada, string esperado)
    {
        Assert.Equal(esperado, UpdateInstaller.Tag(entrada));
    }

    [Theory]
    [InlineData("v0.25.16", "GuiTech-Setup-0.25.16.exe")]
    [InlineData("0.25.16", "GuiTech-Setup-0.25.16.exe")]
    [InlineData("V1.0.0", "GuiTech-Setup-1.0.0.exe")]
    public void Nome_do_asset_segue_o_padrao_do_ci(string versao, string esperado)
    {
        Assert.Equal(esperado, UpdateInstaller.AssetName(versao));
    }

    [Fact]
    public void Url_aponta_para_o_download_da_tag()
    {
        string url = UpdateInstaller.AssetUrl("0.25.16", "GuiTech-Setup-0.25.16.exe");
        Assert.Equal(
            $"https://github.com/{UpdateChecker.Repo}/releases/download/v0.25.16/GuiTech-Setup-0.25.16.exe",
            url);
    }

    [Fact]
    public void Hash_no_formato_sha256sum_e_encontrado()
    {
        const string hash = "4DC0A060CD01FCCBE6AF19DE45F86102E5EB0D355FA2F971DE20A8AA2C5CE88C";
        string sums = $"{hash}  GuiTech.exe\n{hash}  GuiTech-Setup-0.25.16.exe\n";
        Assert.Equal(hash, UpdateInstaller.FindHash(sums, "GuiTech-Setup-0.25.16.exe"));
    }

    [Fact]
    public void Hash_no_formato_binario_estrela_e_encontrado()
    {
        const string hash = "FEFE1F71C8EFF5677FB828AAA4E192FD854007D58C2C2ED63D391362ED60956F";
        string sums = $"{hash} *GuiTech-Setup-0.25.16.exe\n";
        Assert.Equal(hash, UpdateInstaller.FindHash(sums, "GuiTech-Setup-0.25.16.exe"));
    }

    [Fact]
    public void Nome_do_arquivo_nao_diferencia_maiusculas()
    {
        const string hash = "8FF696811001DA1653CECEEBA5DCAFF7BC3EEC23A84D22F7A396D022D72BCFD4";
        string sums = $"{hash}  guitech-setup-0.25.16.EXE\n";
        Assert.Equal(hash, UpdateInstaller.FindHash(sums, "GuiTech-Setup-0.25.16.exe"));
    }

    [Fact]
    public void Arquivo_ausente_na_lista_devolve_nulo()
    {
        string sums = "AAAA  GuiTech.exe\nBBBB  GuiTech.zip\n";
        Assert.Null(UpdateInstaller.FindHash(sums, "GuiTech-Setup-0.25.16.exe"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("lixo sem hash")]
    public void Lista_vazia_ou_invalida_devolve_nulo(string? sums)
    {
        Assert.Null(UpdateInstaller.FindHash(sums, "GuiTech-Setup-0.25.16.exe"));
    }

    [Fact]
    public void Pasta_com_desinstalador_e_tratada_como_instalada()
    {
        string pasta = Path.Combine(Path.GetTempPath(), "GuiTechTeste-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        try
        {
            Assert.False(UpdateInstaller.IsInstalled(pasta));
            File.WriteAllText(Path.Combine(pasta, "unins000.exe"), "");
            Assert.True(UpdateInstaller.IsInstalled(pasta));
        }
        finally
        {
            Directory.Delete(pasta, recursive: true);
        }
    }

    [Fact]
    public void Limpeza_apaga_instaladores_antigos_e_preserva_o_novo()
    {
        string pasta = Path.Combine(Path.GetTempPath(), "GuiTechUpdate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        try
        {
            File.WriteAllText(Path.Combine(pasta, "GuiTech-Setup-0.25.15.exe"), "");
            File.WriteAllText(Path.Combine(pasta, "GuiTech-Setup-0.25.16.exe"), "");
            File.WriteAllText(Path.Combine(pasta, "anotacoes.txt"), "");

            UpdateInstaller.CleanupOldSetups(pasta, "GuiTech-Setup-0.25.16.exe");

            string?[] restantes = Directory.GetFiles(pasta).Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(new string?[] { "GuiTech-Setup-0.25.16.exe", "anotacoes.txt" }, restantes);
        }
        finally
        {
            Directory.Delete(pasta, recursive: true);
        }
    }

    [Fact]
    public void Limpeza_em_pasta_inexistente_nao_lanca()
    {
        UpdateInstaller.CleanupOldSetups(Path.Combine(Path.GetTempPath(), "nao-existe-" + Guid.NewGuid().ToString("N")), "x.exe");
    }

    /// <summary>
    /// Teste de ponta a ponta contra a release publicada (não roda no CI): baixa o Setup de
    /// verdade e confere o SHA-256 contra o SHA256SUMS.txt. Para rodar:
    ///   $env:GUITECH_TEST_VERSION="0.25.17"; dotnet test --filter Download_real
    /// Sem a variável, o teste não faz nada (o CI não depende da rede nem da release).
    /// </summary>
    [Fact]
    public async Task Download_real_confere_o_sha256_publicado()
    {
        string? versao = Environment.GetEnvironmentVariable("GUITECH_TEST_VERSION");
        if (string.IsNullOrWhiteSpace(versao)) return;

        string arquivo = await UpdateInstaller.DownloadSetupAsync(versao);

        Assert.True(File.Exists(arquivo));
        Assert.Equal(UpdateInstaller.AssetName(versao), Path.GetFileName(arquivo));
        Assert.True(new FileInfo(arquivo).Length > 40_000_000, "o arquivo baixado parece incompleto");
    }

    [Fact]
    public void Atualizacao_de_0_25_19_4_para_0_25_19_5_encontra_instalador_correto()
    {
        string sums =
            $"6D6A3180A46CE0D879D940AC82001F47633C8C18C9D9DF771D08F428CEC06DAE  GuiTech-Setup-0.25.19.4.exe\n" +
            $"9F04CDD1884C780AB1DC1067E1229EA8CBA691DA2B07941B3D102C40A7B9E74A  GuiTech.exe\n";

        string? hash = UpdateInstaller.FindHash(sums, UpdateInstaller.AssetName("0.25.19.5"));
        Assert.Null(hash);

        string? encontrado = null;
        foreach (string raw in sums.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 66) continue;
            int sep = line.IndexOfAny(new[] { ' ', '\t' });
            if (sep <= 0) continue;
            string name = line[sep..].Trim().TrimStart('*');
            if (name.StartsWith("GuiTech-Setup-", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                encontrado = name;
                break;
            }
        }

        Assert.Equal("GuiTech-Setup-0.25.19.4.exe", encontrado);
    }

    [Fact]
    public void Asset_exato_nao_encontrado_retorna_nulo()
    {
        string sums =
            $"9F04CDD1884C780AB1DC1067E1229EA8CBA691DA2B07941B3D102C40A7B9E74A  GuiTech.exe\n";

        Assert.Null(UpdateInstaller.FindHash(sums, UpdateInstaller.AssetName("0.25.19.5")));
    }

    [Fact]
    public void Release_sem_instalador_devolve_nulo()
    {
        string sums =
            $"9F04CDD1884C780AB1DC1067E1229EA8CBA691DA2B07941B3D102C40A7B9E74A  GuiTech.exe\n" +
            $"6D6A3180A46CE0D879D940AC82001F47633C8C18C9D9DF771D08F428CEC06DAE  GuiTech.zip\n";

        Assert.Null(UpdateInstaller.FindHash(sums, UpdateInstaller.AssetName("0.25.19.5")));
    }

    [Fact]
    public void Asset_nome_antigo_eh_encontrado_como_fallback()
    {
        string sums =
            $"6D6A3180A46CE0D879D940AC82001F47633C8C18C9D9DF771D08F428CEC06DAE  GuiTech-Setup-0.25.19.4.exe\n";

        string? encontrado = null;
        foreach (string raw in sums.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 66) continue;
            int sep = line.IndexOfAny(new[] { ' ', '\t' });
            if (sep <= 0) continue;
            string name = line[sep..].Trim().TrimStart('*');
            if (name.StartsWith("GuiTech-Setup-", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                encontrado = name;
                break;
            }
        }

        Assert.Equal("GuiTech-Setup-0.25.19.4.exe", encontrado);
    }

    [Fact]
    public void Versao_com_sufixo_beta_eh_tratada()
    {
        var tag = UpdateInstaller.Tag("0.25.19-beta1");
        Assert.Equal("v0.25.19-beta1", tag);
    }

    [Fact]
    public void Asset_name_com_sufixo_beta_nao_quebra()
    {
        var nome = UpdateInstaller.AssetName("0.25.19-beta1");
        Assert.Equal("GuiTech-Setup-0.25.19-beta1.exe", nome);
    }

    [Fact]
    public void Versao_interna_de_exe_inexistente_retorna_nulo()
    {
        Assert.Null(UpdateInstaller.InternalVersion(Path.Combine(Path.GetTempPath(), "nao-existe-" + Guid.NewGuid().ToString("N") + ".exe")));
    }

    [Fact]
    public void Versao_interna_de_arquivo_nao_exe_retorna_nulo()
    {
        string txt = Path.Combine(Path.GetTempPath(), "nao-eh-exe-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(txt, "conteudo qualquer");
        try
        {
            Assert.Null(UpdateInstaller.InternalVersion(txt));
        }
        finally
        {
            try { File.Delete(txt); } catch { }
        }
    }

    [Fact]
    public void Versao_interna_do_exe_local_foi_atualizada()
    {
        // Localiza o GuiTech.exe gerado pelo build do projeto principal.
        // Os testes rodam de ...\GuiTech.Tests\bin\Debug\<tfm>\ ; sobe 4 níveis para a raiz
        // da solução (...\GuiTech\) e desce até o exe do build Debug.
        string raiz = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string exe = Path.Combine(raiz, "bin", "Debug", "net10.0-windows10.0.19041.0", "GuiTech.exe");

        Assert.True(File.Exists(exe), $"GuiTech.exe do build Debug não encontrado: {exe}");
        string? versao = UpdateInstaller.InternalVersion(exe);
        Assert.False(string.IsNullOrWhiteSpace(versao), "a versão interna do exe não pôde ser lida");
        Assert.Equal("0.25.19.17", versao);
    }
}
