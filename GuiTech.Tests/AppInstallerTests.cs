using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Confirmação da instalação pelo identificador exato do winget (análise da saída, sem executar o winget).
/// </summary>
public class AppInstallerTests
{
    [Fact]
    public void Pacote_presente_na_lista_confirma_instalacao()
    {
        string saida = """
            Nome   ID            Versão
            ---------------------------------------
            Steam  Valve.Steam   2.10.91.91
            """;

        Assert.True(AppInstaller.ListConfirms(saida, "Valve.Steam"));
    }

    [Fact]
    public void Id_parecido_mas_diferente_nao_confirma()
    {
        string saida = "SteamExtra  Valve.SteamExtra  1.0";
        Assert.False(AppInstaller.ListConfirms(saida, "Valve.Steam"));
    }

    [Fact]
    public void Prefixo_de_outro_pacote_nao_confirma()
    {
        Assert.False(AppInstaller.ListConfirms("XValve.Steam  1.0", "Valve.Steam"));
    }

    [Fact]
    public void Mensagem_de_nenhum_pacote_nao_confirma()
    {
        Assert.False(AppInstaller.ListConfirms("No installed package found matching input criteria.", "Valve.Steam"));
        Assert.False(AppInstaller.ListConfirms("Nenhum pacote instalado encontrado.", "Valve.Steam"));
    }

    [Fact]
    public void Saida_vazia_ou_nula_nao_confirma()
    {
        Assert.False(AppInstaller.ListConfirms(null, "Valve.Steam"));
        Assert.False(AppInstaller.ListConfirms("", "Valve.Steam"));
    }

    [Fact]
    public void Identificador_vazio_nao_confirma()
    {
        Assert.False(AppInstaller.ListConfirms("Steam  Valve.Steam  1.0", ""));
    }

    [Fact]
    public void Status_diferencia_confirmado_de_falha_e_inconclusivo()
    {
        Assert.True(new InstallResult(InstallStatus.Confirmed, "ok").Ok);
        Assert.False(new InstallResult(InstallStatus.Failed, "erro").Ok);
        Assert.False(new InstallResult(InstallStatus.Inconclusive, "não sei").Ok);
    }
}
