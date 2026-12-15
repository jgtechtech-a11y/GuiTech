using System.IO;
using GuiTech;
using Xunit;

namespace GuiTech.Tests;

/// <summary>
/// M5/M7: o modo silencioso só mede (inclusive memória) e "sem permissão" nunca é relatado
/// como "arquivo em uso" nem vira item OK.
/// </summary>
public sealed class PcCheckFixTests
{
    [Fact]
    public void Modo_silencioso_nao_libera_cache_nem_memoria()
    {
        var fix = PcCheck.Fix(new AppSettings(), silent: true);

        Assert.Equal(0, fix.CacheFreedBytes);
        Assert.Equal(0, fix.MemoryFreedBytes);
        Assert.Equal(0, fix.FreedBytes);
        Assert.Equal(0, fix.RemovedStartup);
        Assert.Empty(fix.Done);
        Assert.Contains(fix.Skipped, s => s.Contains("nada foi devolvido automaticamente", StringComparison.OrdinalIgnoreCase));
    }

    private static PcCheckReport ReportWithCacheItem(PcCheckLevel level)
    {
        var report = new PcCheckReport();
        report.Items.Add(new PcCheckItem
        {
            Level = level,
            Title = "Temporários e cache",
            Detail = "200 MB de cache",
            Bytes = 200 * 1024 * 1024,
        });
        return report;
    }

    [Fact]
    public void Arquivo_sem_permissao_nao_vira_ok_nem_e_chamado_de_em_uso()
    {
        var after = ReportWithCacheItem(PcCheckLevel.Suggestion);
        var fix = new PcFixReport
        {
            CacheDeniedFiles = 3,
            CacheDeniedBytes = 1024 * 1024,
        };

        PcCheck.ApplyFixResult(after, before: null, fix);

        var item = Assert.Single(after.Items);
        Assert.Equal(PcCheckLevel.Suggestion, item.Level);
        Assert.Contains("sem permissão", item.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("abertos por outros programas", item.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Arquivo_em_uso_sem_negados_continua_ok()
    {
        var after = ReportWithCacheItem(PcCheckLevel.Suggestion);
        var fix = new PcFixReport
        {
            CacheKeptFiles = 2,
            CacheKeptBytes = 1024 * 1024,
        };

        PcCheck.ApplyFixResult(after, before: null, fix);

        var item = Assert.Single(after.Items);
        Assert.Equal(PcCheckLevel.Ok, item.Level);
        Assert.Contains("abertos por outros", item.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Negado_e_em_uso_juntos_mantem_a_sugestao_com_os_dois_motivos_separados()
    {
        var after = ReportWithCacheItem(PcCheckLevel.Suggestion);
        var fix = new PcFixReport
        {
            CacheKeptFiles = 1,
            CacheKeptBytes = 512 * 1024,
            CacheDeniedFiles = 1,
            CacheDeniedBytes = 512 * 1024,
        };

        PcCheck.ApplyFixResult(after, before: null, fix);

        var item = Assert.Single(after.Items);
        Assert.Equal(PcCheckLevel.Suggestion, item.Level);
        Assert.Contains("sem permissão", item.Detail, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class SystemCleanerDeniedTests
{
    [Fact]
    public void Clean_distingue_apagado_em_uso_e_sem_permissao()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"guitech-clean-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string deletable = Path.Combine(dir, "apagavel.tmp");
        string locked = Path.Combine(dir, "em-uso.tmp");
        string readOnly = Path.Combine(dir, "somente-leitura.tmp");
        File.WriteAllText(deletable, new string('a', 100));
        File.WriteAllText(locked, new string('b', 200));
        File.WriteAllText(readOnly, new string('c', 300));
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);

        try
        {
            using var lockStream = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var target = new CleanTarget { Key = "teste", Name = "Teste", Folders = new[] { dir } };

            var report = SystemCleaner.Clean(new[] { target });

            Assert.Equal(1, report.Deleted);
            Assert.Equal(100, report.FreedBytes);
            Assert.Equal(1, report.Denied);
            Assert.Equal(300, report.DeniedBytes);
            // Kept inclui o negado (contrato atual do relatório); o "em uso" é Kept - Denied.
            Assert.Equal(2, report.Kept);
            Assert.False(File.Exists(deletable));
            Assert.True(File.Exists(locked));
            Assert.True(File.Exists(readOnly));
        }
        finally
        {
            try { File.SetAttributes(readOnly, FileAttributes.Normal); } catch { }
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
