using GuiTech;
using Xunit;

namespace GuiTech.Tests;

public sealed class RamOptimizerSafetyTests
{
    [Fact]
    public void Modo_teste_nunca_migra_inicializacao_real()
    {
        Assert.False(App.ShouldMigrateAutoStart(testMode: true));
        Assert.True(App.ShouldMigrateAutoStart(testMode: false));
    }

    [Fact]
    public void Allowlist_de_escrita_aceita_somente_hkcu_startup_approved_run()
    {
        Assert.True(RamStartupIdentityRules.IsWritableApproval(new RamRegistryLocation
        {
            Hive = RamRegistryHiveKind.CurrentUser,
            View = RamRegistryViewKind.Default,
            KeyPath = RamStartupIdentityRules.ApprovedRunPath,
            ValueName = "App",
        }));
    }

    [Theory]
    [InlineData(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry64, RamStartupIdentityRules.ApprovedRunPath)]
    [InlineData(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.ApprovedRunOncePath)]
    [InlineData(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupIdentityRules.ApprovedFolderPath)]
    public void Escopos_nao_aprovados_nao_podem_receber_escrita(
        RamRegistryHiveKind hive, RamRegistryViewKind view, string path)
    {
        Assert.False(RamStartupIdentityRules.IsWritableApproval(new RamRegistryLocation
        {
            Hive = hive,
            View = view,
            KeyPath = path,
            ValueName = "App",
        }));
    }
}
