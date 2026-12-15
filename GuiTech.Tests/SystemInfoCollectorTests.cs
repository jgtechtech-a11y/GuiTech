using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class SystemInfoCollectorTests
{
    [Fact]
    public void Data_do_wmi_valida_e_convertida()
    {
        Assert.Equal("15/12/2023", SystemInfoCollector.WmiDate("20231215000000.000000+000"));
    }

    [Fact]
    public void Data_do_wmi_vazia_ou_invalida_vira_traco()
    {
        // Win32_BIOS.ReleaseDate pode vir nulo em algumas máquinas: antes o app mostrava
        // "Erro ao ler" na categoria inteira em vez de apenas "—" na data.
        Assert.Equal("—", SystemInfoCollector.WmiDate(null));
        Assert.Equal("—", SystemInfoCollector.WmiDate(""));
        Assert.Equal("—", SystemInfoCollector.WmiDate("   "));
        Assert.Equal("—", SystemInfoCollector.WmiDate("nao-e-data"));
        Assert.Equal("—", SystemInfoCollector.WmiDate("2023"));
    }
}
