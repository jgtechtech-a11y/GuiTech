using GuiTech;
using System.IO;
using Xunit;

namespace GuiTech.Tests;

/// <summary>Backup e restauração de drivers: leitura do pnputil e textos do resultado.</summary>
public class DriverBackupTests
{
    [Fact]
    public void Pasta_do_backup_usa_data_e_hora()
    {
        Assert.Equal("20261204-2216", DriverManager.BackupFolderName(new DateTime(2026, 12, 4, 22, 16, 0)));
    }

    [Fact]
    public void Nomes_publicados_saem_da_saida_em_portugues()
    {
        var nomes = DriverManager.ParsePublishedNames(new[]
        {
            "Utilitário PnP da Microsoft",
            "Nome Publicado:     oem16.inf",
            "Nome Original:      amdafd.inf",
            "Nome Publicado: oem9.inf",
        });

        Assert.Equal("oem16.inf|oem9.inf", string.Join("|", nomes.OrderBy(n => n)));
    }

    [Fact]
    public void Nomes_publicados_saem_da_saida_em_ingles()
    {
        var nomes = DriverManager.ParsePublishedNames(new[]
        {
            "Published Name:         OEM42.INF",
            "Driver package added successfully.",
        });

        Assert.Single(nomes);
        Assert.Contains("oem42.inf", nomes);
    }

    [Fact]
    public void Inf_de_fabricante_nao_conta_como_nome_publicado()
    {
        var nomes = DriverManager.ParsePublishedNames(new[]
        {
            "Adding driver package:  amdafd.inf",
            "Driver package added successfully.",
        });

        Assert.Empty(nomes);
    }

    [Fact]
    public void Resultado_da_restauracao_conta_o_que_entrou()
    {
        var r = new DriverManager.DriverRestoreResult(Packages: 3, Added: 2, ExitCode: 0, Error: null);

        Assert.True(r.Ok);
        Assert.Contains("3 pacotes", r.Summary);
        Assert.Contains("2 novo", r.Summary);
        Assert.Contains("Reinicie o PC", r.Summary);
    }

    [Fact]
    public void Restauracao_sem_pacotes_novos_avisa_que_ja_estavam()
    {
        var r = new DriverManager.DriverRestoreResult(Packages: 5, Added: 0, ExitCode: 0, Error: null);

        Assert.True(r.Ok);
        Assert.Contains("já estavam", r.Summary);
    }

    [Fact]
    public void Restauracao_com_erro_mostra_o_codigo()
    {
        var r = new DriverManager.DriverRestoreResult(Packages: 0, Added: 0, ExitCode: 5, Error: "acesso negado.");

        Assert.False(r.Ok);
        Assert.Contains("acesso negado", r.Summary);
        Assert.Contains("não terminou", r.Summary);
    }

    [Fact]
    public void Tamanho_do_backup_fica_legivel()
    {
        long mb = 350L * 1024 * 1024;
        Assert.Equal("350 MB", new DriverManager.DriverBackup("x", DateTime.Now, 10, mb).SizeText);
        // O tamanho acompanha a cultura da máquina (pt-BR usa vírgula; o CI em inglês usa ponto).
        Assert.Equal((1.5).ToString("0.0") + " GB", new DriverManager.DriverBackup("x", DateTime.Now, 10,
            (long)(1.5 * 1024 * 1024 * 1024)).SizeText);
        Assert.Equal("1 driver", new DriverManager.DriverBackup("x", DateTime.Now, 1, 2048).DriversText);
    }

    [Fact]
    public void Lista_de_backups_ignora_pastas_vazias_e_instaladores()
    {
        string root = Path.Combine(Path.GetTempPath(), "gt-backups-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "20260101-1000", "amdafd"));
            File.WriteAllText(Path.Combine(root, "20260101-1000", "amdafd", "amdafd.inf"), "");
            Directory.CreateDirectory(Path.Combine(root, "20260202-0900"));
            File.WriteAllText(Path.Combine(root, "20260202-0900", "net.inf"), "");
            Directory.CreateDirectory(Path.Combine(root, "Instaladores"));
            File.WriteAllText(Path.Combine(root, "Instaladores", "driver.inf"), "");
            Directory.CreateDirectory(Path.Combine(root, "vazio"));

            var list = DriverManager.ListBackups(root);

            Assert.Equal(2, list.Count);
            Assert.Equal("20260202-0900", Path.GetFileName(list[0].Path));
            Assert.Equal(1, list[0].Drivers);
            Assert.Equal("20260101-1000", Path.GetFileName(list[1].Path));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Conferencia_le_o_manifesto_sem_instalar_nada()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gt-backup-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "amdafd"));
            File.WriteAllText(Path.Combine(dir, "amdafd", "amdafd.inf"), "[Version]\nSignature=\"$Windows NT$\"\n");
            File.WriteAllText(Path.Combine(dir, "amdafd", "amdafd.sys"), new string('x', 4096));
            File.WriteAllText(Path.Combine(dir, "backup-info.json"),
                "{\"CriadoEm\":\"2026-12-04T22:41:58\",\"Computador\":\"DESKTOP-TESTE\"," +
                "\"Windows\":\"Windows 11\",\"Pacotes\":1,\"Dispositivos\":[{\"Device\":\"a\"},{\"Device\":\"b\"}]}");

            var info = DriverManager.InspectBackup(dir);

            Assert.True(info.Ok);
            Assert.Equal(1, info.Packages);
            Assert.Equal(2, info.DeclaredDevices);
            Assert.Equal(new DateTime(2026, 12, 4, 22, 41, 58), info.When);
            Assert.Contains("DESKTOP-TESTE", info.Report);
            Assert.Contains("Dispositivos listados: 2", info.Report);
            Assert.Contains("somente leitura", info.Report);
            Assert.DoesNotContain("divergente", info.Headline);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Conferencia_sem_manifesto_ainda_serve_para_restaurar()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gt-backup-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "net.inf"), "[Version]\nSignature=\"$Windows NT$\"\n");

            var info = DriverManager.InspectBackup(dir);

            Assert.True(info.Ok);
            Assert.Contains("Sem manifesto", info.Report);
            Assert.Equal(DriverManager.BackupIntegrity.Inconclusive, info.Integrity);
            Assert.Contains("restauração com ressalvas", info.Headline);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Conferencia_avisa_quando_a_pasta_nao_tem_inf()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gt-backup-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "leiame.txt"), "nada");

            var info = DriverManager.InspectBackup(dir);

            Assert.False(info.Ok);
            Assert.Contains("não tem pacotes", info.Report);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Conferencia_avisa_se_o_manifesto_diverge_da_pasta()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gt-backup-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "net.inf"), "[Version]\nSignature=\"$Windows NT$\"\n");
            File.WriteAllText(Path.Combine(dir, "backup-info.json"),
                "{\"Pacotes\":5,\"Dispositivos\":[]}");

            var info = DriverManager.InspectBackup(dir);

            Assert.True(info.Ok);
            Assert.Contains("manifesto divergente", info.Headline);
            Assert.Contains("Atenção", info.Report);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static string NovaPasta()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gt-backup-integrity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void InfValido(string dir, string nome = "net.inf")
    {
        File.WriteAllText(Path.Combine(dir, nome), "[Version]\nSignature=\"$Windows NT$\"\n");
    }

    [Fact]
    public void Backup_com_manifesto_e_arquivos_conferidos_e_completo()
    {
        string dir = NovaPasta();
        try
        {
            InfValido(dir);
            File.WriteAllText(Path.Combine(dir, "net.sys"), new string('x', 100));
            long infBytes = new FileInfo(Path.Combine(dir, "net.inf")).Length;
            File.WriteAllText(Path.Combine(dir, "backup-info.json"),
                "{\"Pacotes\":1,\"Arquivos\":[{\"Caminho\":\"net.inf\",\"Bytes\":" + infBytes + "},{\"Caminho\":\"net.sys\",\"Bytes\":100}]}");

            var info = DriverManager.InspectBackup(dir);

            Assert.True(info.HasFileList);
            Assert.Equal(DriverManager.BackupIntegrity.Complete, info.Integrity);
            Assert.Contains("pronto para restaurar", info.Headline);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Inf_vazio_marca_backup_como_incompleto()
    {
        string dir = NovaPasta();
        try
        {
            File.WriteAllText(Path.Combine(dir, "vazio.inf"), "");
            InfValido(dir, "bom.inf");
            File.WriteAllText(Path.Combine(dir, "backup-info.json"), "{\"Pacotes\":2}");

            var info = DriverManager.InspectBackup(dir);

            Assert.Equal(DriverManager.BackupIntegrity.Incomplete, info.Integrity);
            Assert.Contains("vazio.inf", string.Join(" ", info.Problems));
            Assert.DoesNotContain("pronto para restaurar", info.Headline);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Arquivo_do_manifesto_ausente_e_incompleto()
    {
        string dir = NovaPasta();
        try
        {
            InfValido(dir);
            long infBytes = new FileInfo(Path.Combine(dir, "net.inf")).Length;
            File.WriteAllText(Path.Combine(dir, "backup-info.json"),
                "{\"Pacotes\":1,\"Arquivos\":[{\"Caminho\":\"net.inf\",\"Bytes\":" + infBytes + "},{\"Caminho\":\"net.sys\",\"Bytes\":100}]}");

            var info = DriverManager.InspectBackup(dir);

            Assert.Equal(DriverManager.BackupIntegrity.Incomplete, info.Integrity);
            Assert.Contains("net.sys", string.Join(" ", info.Problems));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Arquivo_com_tamanho_alterado_e_incompleto()
    {
        string dir = NovaPasta();
        try
        {
            InfValido(dir);
            File.WriteAllText(Path.Combine(dir, "backup-info.json"),
                "{\"Pacotes\":1,\"Arquivos\":[{\"Caminho\":\"net.inf\",\"Bytes\":999}]}");

            var info = DriverManager.InspectBackup(dir);

            Assert.Equal(DriverManager.BackupIntegrity.Incomplete, info.Integrity);
            Assert.Contains("tamanho mudou", string.Join(" ", info.Problems));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Sem_manifesto_a_integridade_fica_inconclusiva()
    {
        string dir = NovaPasta();
        try
        {
            InfValido(dir);
            var info = DriverManager.InspectBackup(dir);

            Assert.Equal(DriverManager.BackupIntegrity.Inconclusive, info.Integrity);
            Assert.Contains("com ressalvas", info.Headline);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Manifesto_com_pacotes_mas_sem_lista_de_arquivos_e_inconclusivo()
    {
        string dir = NovaPasta();
        try
        {
            InfValido(dir);
            File.WriteAllText(Path.Combine(dir, "backup-info.json"), "{\"Pacotes\":1}");

            var info = DriverManager.InspectBackup(dir);

            Assert.False(info.HasFileList);
            Assert.Equal(DriverManager.BackupIntegrity.Inconclusive, info.Integrity);
            Assert.DoesNotContain("íntegro", info.Headline);
            Assert.DoesNotContain("pronto para restaurar", info.Headline);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Inf_sem_secao_version_nao_e_pacote_valido()
    {
        string dir = NovaPasta();
        try
        {
            File.WriteAllText(Path.Combine(dir, "texto.inf"), "isso não é um driver");
            var info = DriverManager.InspectBackup(dir);

            Assert.Equal(DriverManager.BackupIntegrity.Incomplete, info.Integrity);
            Assert.Contains("[Version]", string.Join(" ", info.Problems));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
