using System.Text.Json;
using GuiTech;
using Microsoft.Win32;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// Snapshot do estado original do Registro. Só leitura: nenhum valor é criado, alterado ou apagado
/// nos testes (a escrita real no Registro não é exercitada aqui).
/// </summary>
public class DebloatBackupTests
{
    [Fact]
    public void Chave_inexistente_e_registrada_como_inexistente()
    {
        string caminho = @"Software\GuiTech-teste-inexistente-" + Guid.NewGuid().ToString("N");
        var snap = DebloatBackup.Snapshot(Registry.CurrentUser, caminho, "Valor");

        Assert.False(snap.KeyExisted);
        Assert.False(snap.ValueExisted);
        Assert.Null(snap.Kind);
        Assert.True(snap.Restorable); // voltar a "não existir" é sempre possível
    }

    [Fact]
    public void Valor_inexistente_em_chave_existente_preserva_a_chave()
    {
        // HKCU\Environment existe no Windows; o nome do valor é propositalmente improvável.
        var snap = DebloatBackup.Snapshot(Registry.CurrentUser, "Environment", "GuiTechValorQueNaoExiste123");

        Assert.True(snap.KeyExisted);
        Assert.False(snap.ValueExisted);
    }

    [Fact]
    public void Snapshot_serializado_mantem_tipo_e_conteudo_originais()
    {
        var original = new DebloatValueSnapshot(
            Registry.CurrentUser.Name, @"Software\Teste", "Lista",
            KeyExisted: true, ValueExisted: true, Kind: "MultiString",
            Data: JsonSerializer.Serialize(new[] { "a", "b" }));

        var clone = JsonSerializer.Deserialize<DebloatValueSnapshot>(JsonSerializer.Serialize(original));

        Assert.NotNull(clone);
        Assert.Equal(original.KeyExisted, clone!.KeyExisted);
        Assert.Equal(original.ValueExisted, clone.ValueExisted);
        Assert.Equal("MultiString", clone.Kind);
        Assert.Equal(new[] { "a", "b" }, JsonSerializer.Deserialize<string[]>(clone.Data!));
    }

    [Fact]
    public void Tipo_desconhecido_nao_e_tratado_como_restauravel()
    {
        var snap = new DebloatValueSnapshot("HKEY_CURRENT_USER", "Software\\X", "V",
            true, true, "Unknown", null);

        Assert.False(snap.Restorable); // não pode fingir que restaurou um valor que não sabe regravar
    }

    [Fact]
    public void Sem_snapshot_o_item_e_informado_como_sem_original()
    {
        Assert.False(DebloatBackup.Has("item-que-nunca-foi-aplicado-" + Guid.NewGuid().ToString("N")));
    }
}
