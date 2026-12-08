using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Filtros de eventos de hardware/vídeo. Níveis: 1 Critical, 2 Error, 3 Warning, 4 Information, 5 Verbose.
/// Nenhum log real é lido aqui.
/// </summary>
public class CrashHistoryFilterTests
{
    [Fact]
    public void Tdr_pelo_provedor_display_conta_como_reinicio_de_gpu()
    {
        Assert.True(CrashHistory.IsGpuResetEvent("Display", 4101, 3));
    }

    [Fact]
    public void Tdr_nvidia_conta()
    {
        Assert.True(CrashHistory.IsGpuResetEvent("nvlddmkm", 13, 2));
        Assert.True(CrashHistory.IsGpuResetEvent("nvlddmkm", 153, 3));
    }

    [Fact]
    public void Evento_informativo_da_amd_nao_e_reinicio_de_gpu()
    {
        Assert.False(CrashHistory.IsGpuResetEvent("amdkmdag", 102, 4));
        Assert.False(CrashHistory.IsGpuResetEvent("amdkmdag", 0, 5));
    }

    [Fact]
    public void Erro_real_da_amd_conta()
    {
        Assert.True(CrashHistory.IsGpuResetEvent("amdkmdag", 4098, 2));
        Assert.True(CrashHistory.IsGpuResetEvent("amdkmdag", 4101, 3));
    }

    [Fact]
    public void Outros_provedores_nao_entram_na_contagem_de_gpu()
    {
        Assert.False(CrashHistory.IsGpuResetEvent("disk", 11, 2));
        Assert.False(CrashHistory.IsGpuResetEvent("Display", 9999, 4));
    }

    [Fact]
    public void Whea_erro_e_aviso_contam_como_hardware()
    {
        Assert.True(CrashHistory.IsHardwareErrorEvent("Microsoft-Windows-WHEA-Logger", 1, 2));
        Assert.True(CrashHistory.IsHardwareErrorEvent("Microsoft-Windows-WHEA-Logger", 19, 3));
        Assert.True(CrashHistory.IsHardwareErrorEvent("Microsoft-Windows-WHEA-Logger", 18, 1));
    }

    [Fact]
    public void Whea_informativo_nao_conta()
    {
        Assert.False(CrashHistory.IsHardwareErrorEvent("Microsoft-Windows-WHEA-Logger", 2, 4));
        Assert.False(CrashHistory.IsHardwareErrorEvent("Microsoft-Windows-WHEA-Logger", 5, 5));
    }

    [Fact]
    public void Filtro_whea_nao_aceita_outro_provedor()
    {
        Assert.False(CrashHistory.IsHardwareErrorEvent("disk", 1, 2));
    }
}
