using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuiTech;

public enum AnrInstallState
{
    NotInstalled,
    Installed,
    /// <summary>Existe uma pasta OptiScaler sem nr_fg_install.json (instalação de terceiros/add-on).</summary>
    ThirdPartyOptiScaler,
}

public sealed record AnrInstallResult(string Proxy, bool KeptIni, IReadOnlyList<string> MissingVcRuntime);

public sealed record AnrInspection(AnrInstallState State, string? Proxy, bool GameRunning, string? RunningProcess);

/// <summary>
/// Instala/remove o ANR FG (Apex Neural Rendering V.B20 + OptiScaler) numa pasta de jogo, portando
/// a mesma lógica de install.ps1/uninstall.ps1 do pacote oficial: copia o OptiScaler como proxy
/// (dxgi.dll, ou winmm.dll em jogos só-Vulkan), guarda backup dos arquivos originais em
/// OptiScaler\nr_fg_backup e registra os hashes em OptiScaler\nr_fg_install.json.
/// O pacote zip oficial vai embutido no executável; nada é baixado da rede.
/// </summary>
public static class AnrInstaller
{
    public const string PackageVersion = "V.B20";
    public const string PackageResourceName = "anr-fg-V.B20-full.zip";
    /// <summary>SHA-256 do Assets\anr\anr-fg-V.B20-full.zip oficial (confere antes de extrair).</summary>
    public const string PackageZipSha256 = "999e8b08ac177749880d75018bbe02f6d184730bbd3bb13b68633860bf491598";
    public const string OptiScalerSourceUrl = "https://github.com/apex-compute/ANR/releases/download/FG-V.B20/anr-fg-V.B20-full-optiscaler-source.zip";

    private const string RecordName = "nr_fg_install.json";
    private const string BackupFolder = "nr_fg_backup";
    private static readonly string[] AllowedProxies = { "dxgi.dll", "winmm.dll", "version.dll" };
    private static readonly string[] VcRuntimeFiles = { "MSVCP140.dll", "MSVCP140_ATOMIC_WAIT.dll", "VCRUNTIME140.dll", "VCRUNTIME140_1.dll" };
    private static readonly object Gate = new();

    /// <summary>Pasta onde o pacote embutido é extraído uma única vez (%LOCALAPPDATA%\GuiTech\anr\FG-V.B20).</summary>
    public static string CacheDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GuiTech", "anr", "FG-" + PackageVersion);

    // ---------------------------------------------------------------- pacote embutido

    /// <summary>Extrai o zip oficial embutido para o cache (com conferência de SHA-256) e devolve a pasta do pacote.</summary>
    public static string EnsurePackageExtracted()
    {
        string dir = GuiTechTestIsolation.ResolveWritableDirectory(CacheDirectory, "anr");
        string marker = Path.Combine(dir, "package.sha256");
        string packageGame = Path.Combine(dir, "game");
        lock (Gate)
        {
            if (File.Exists(marker) && File.Exists(Path.Combine(packageGame, "dxgi.dll")) &&
                string.Equals(File.ReadAllText(marker).Trim(), PackageZipSha256, StringComparison.OrdinalIgnoreCase))
                return dir;

            var asm = typeof(AnrInstaller).Assembly;
            using var stream = asm.GetManifestResourceStream(PackageResourceName)
                ?? throw new InvalidOperationException($"Pacote embutido {PackageResourceName} não encontrado no executável.");
            string parent = Path.GetDirectoryName(dir)!;
            Directory.CreateDirectory(parent);
            string tmpZip = Path.Combine(parent, $"package-{Guid.NewGuid():N}.tmp");
            string tmpDir = dir + $".tmp-{Guid.NewGuid():N}";
            try
            {
                string sha;
                using (var fs = new FileStream(tmpZip, FileMode.CreateNew, FileAccess.Write))
                using (var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    byte[] buf = new byte[81920];
                    int n;
                    while ((n = stream.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        sha256.AppendData(buf, 0, n);
                    }
                    sha = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant();
                }
                if (!string.Equals(sha, PackageZipSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"O pacote ANR embutido está corrompido (SHA-256 {sha}).");

                ZipFile.ExtractToDirectory(tmpZip, tmpDir);
                if (!File.Exists(Path.Combine(tmpDir, "game", "dxgi.dll")))
                    throw new InvalidDataException("O pacote ANR embutido não contém game\\dxgi.dll.");
                File.WriteAllText(Path.Combine(tmpDir, "package.sha256"), PackageZipSha256, Encoding.ASCII);

                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.Move(tmpDir, dir);
                return dir;
            }
            finally
            {
                TryDelete(tmpZip);
                if (Directory.Exists(tmpDir)) TryDeleteDir(tmpDir);
            }
        }
    }

    // ---------------------------------------------------------------- inspeção

    public static AnrInspection Inspect(string gameDir)
    {
        string dir = Normalize(gameDir);
        AnrRecord? record = TryReadRecord(Path.Combine(dir, "OptiScaler", RecordName));
        AnrInstallState state;
        if (File.Exists(Path.Combine(dir, "OptiScaler", RecordName)))
            state = AnrInstallState.Installed;
        else if (Directory.Exists(Path.Combine(dir, "OptiScaler")))
            state = AnrInstallState.ThirdPartyOptiScaler;
        else
            state = AnrInstallState.NotInstalled;

        string? proxy = state == AnrInstallState.Installed ? (string.IsNullOrWhiteSpace(record?.Proxy) ? "dxgi.dll" : record!.Proxy) : null;
        var running = RunningProcessIn(dir);
        return new AnrInspection(state, proxy, running != null, running?.Name);
    }

    /// <summary>Processo em execução cuja imagem está dentro da pasta (melhor esforço; processos elevados podem não ser lidos).</summary>
    public static (int Pid, string Name)? RunningProcessIn(string gameDir)
    {
        string dir = Normalize(gameDir);
        string prefix = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                string? path = p.MainModule?.FileName;
                if (path != null && Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return (p.Id, p.ProcessName);
            }
            catch { }
            finally { p.Dispose(); }
        }
        return null;
    }

    // ---------------------------------------------------------------- instalar

    /// <summary>Instala o ANR FG na pasta do jogo usando o pacote extraído (<paramref name="packageRoot"/>\game).</summary>
    public static AnrInstallResult Install(string gameDir, string packageRoot, string? proxyOverride = null)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Instalar ANR FG");
        string game = Normalize(gameDir);
        string srcGame = Path.Combine(Normalize(packageRoot), "game");
        if (!Directory.Exists(game)) throw new DirectoryNotFoundException($"Pasta do jogo não encontrada: {game}");
        if (!Directory.EnumerateFiles(game, "*.exe", SearchOption.TopDirectoryOnly).Any())
            throw new InvalidOperationException("Não há nenhum .exe na pasta do jogo.");
        if (!File.Exists(Path.Combine(srcGame, "dxgi.dll")))
            throw new InvalidOperationException("O pacote do ANR FG não foi encontrado (falta game\\dxgi.dll).");

        var running = RunningProcessIn(game);
        if (running != null)
            throw new InvalidOperationException($"Feche o jogo antes de instalar o ANR FG ({running.Value.Name} está em execução).");

        string opti = Path.Combine(game, "OptiScaler");
        string recordPath = Path.Combine(opti, RecordName);
        string backup = Path.Combine(opti, BackupFolder);

        AnrRecord? previous = File.Exists(recordPath) ? ReadRecord(recordPath) : null;
        if (Directory.Exists(opti) && !File.Exists(recordPath))
            throw new InvalidOperationException(
                "A pasta OptiScaler deste jogo não foi instalada pelo Gui_Tech. Para um OptiScaler existente use o pacote add-on oficial do ANR.");

        // Proxy: o de uma instalação anterior, senão o escolhido, senão dxgi.dll (winmm.dll em jogo só-Vulkan).
        string proxy = !string.IsNullOrWhiteSpace(previous?.Proxy) ? previous!.Proxy! : proxyOverride ?? DetectProxy(game);
        if (!AllowedProxies.Contains(proxy, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Proxy inválido: {proxy}. Use dxgi.dll, winmm.dll ou version.dll.");
        proxy = proxy.ToLowerInvariant();

        string newDir = Path.Combine(opti, "custom", "Apex Neural Rendering FG");
        var info = new AnrRecord { Proxy = proxy };
        Directory.CreateDirectory(backup);

        if (previous != null)
        {
            foreach (var kv in previous.Originals) info.Originals[kv.Key] = kv.Value;
        }
        else
        {
            foreach (string f in new[] { proxy, "OptiScaler.ini" })
            {
                string p = Path.Combine(game, f);
                if (!File.Exists(p)) continue;
                string backupFile = Path.Combine(backup, f);
                File.Copy(p, backupFile, true);
                string original = Hash(p);
                if (!string.Equals(Hash(backupFile), original, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"O backup de {f} não confere com o original; nada foi alterado.");
                info.Originals[f] = original;
            }
            WriteRecord(recordPath, info);
        }

        // Pasta antiga de outro nome (nrfg) instalada por alguma versão anterior do pacote.
        string oldDir = Path.Combine(opti, "custom", "nrfg");
        if (Directory.Exists(oldDir))
        {
            if (Directory.Exists(newDir)) Directory.Delete(oldDir, true);
            else Directory.Move(oldDir, newDir);
        }

        // Mantém o nr_fg.ini que o usuário já ajustou.
        string ini = Path.Combine(newDir, "dlssg", "nr_fg.ini");
        byte[]? keep = File.Exists(ini) ? File.ReadAllBytes(ini) : null;

        foreach (var entry in new DirectoryInfo(srcGame).EnumerateFileSystemInfos())
        {
            if (entry is FileInfo fi && fi.Name.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase)) continue;
            if (entry is DirectoryInfo di) CopyDirectory(di.FullName, Path.Combine(game, di.Name));
            else File.Copy(entry.FullName, Path.Combine(game, entry.Name), true);
        }
        File.Copy(Path.Combine(srcGame, "dxgi.dll"), Path.Combine(game, proxy), true);
        if (keep != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
            File.WriteAllBytes(ini, keep);
        }

        info.Installed.Clear();
        info.Installed[proxy] = Hash(Path.Combine(game, proxy));
        string optiIni = Path.Combine(game, "OptiScaler.ini");
        if (File.Exists(optiIni)) info.Installed["OptiScaler.ini"] = Hash(optiIni);
        info.InstalledAt = DateTime.UtcNow.ToString("o");
        WriteRecord(recordPath, info);

        var missingVc = VcRuntimeFiles.Where(f => !File.Exists(Path.Combine(Environment.SystemDirectory, f))).ToList();
        return new AnrInstallResult(proxy, keep != null, missingVc);
    }

    /// <summary>Instala usando o pacote oficial embutido no executável.</summary>
    public static AnrInstallResult InstallFromEmbedded(string gameDir, string? proxyOverride = null)
        => Install(gameDir, EnsurePackageExtracted(), proxyOverride);

    // ---------------------------------------------------------------- remover

    /// <summary>Remove o ANR FG e restaura os arquivos originais guardados no backup.</summary>
    public static void Uninstall(string gameDir)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Remover ANR FG");
        string game = Normalize(gameDir);
        string opti = Path.Combine(game, "OptiScaler");
        string recordPath = Path.Combine(opti, RecordName);
        if (!File.Exists(recordPath))
            throw new InvalidOperationException("O ANR FG não está instalado nesta pasta pelo Gui_Tech.");

        var running = RunningProcessIn(game);
        if (running != null)
            throw new InvalidOperationException($"Feche o jogo antes de remover o ANR FG ({running.Value.Name} está em execução).");

        var info = ReadRecord(recordPath);
        string proxy = !string.IsNullOrWhiteSpace(info.Proxy) ? info.Proxy! : "dxgi.dll";

        // Confere todos os backups antes de alterar qualquer arquivo.
        var restores = new List<(string Backup, string Current)>();
        foreach (string f in new[] { proxy, "OptiScaler.ini" })
        {
            string current = Path.Combine(game, f);
            string backupFile = Path.Combine(opti, BackupFolder, f);
            if (info.Originals.TryGetValue(f, out var original) && !string.IsNullOrWhiteSpace(original))
            {
                if (!File.Exists(backupFile) || !string.Equals(Hash(backupFile), original, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"O backup de {f} não confere com o original; nada foi alterado.");
                restores.Add((backupFile, current));
            }
            else if (File.Exists(current))
            {
                File.Delete(current);
            }
        }
        foreach (var (backupFile, current) in restores) File.Copy(backupFile, current, true);

        TryDelete(Path.Combine(game, "OptiScaler.log"));
        Directory.Delete(opti, true);
    }

    // ---------------------------------------------------------------- proxy / exe

    /// <summary>
    /// Regra do instalador oficial: dxgi.dll; se o maior .exe da pasta cita vulkan-1.dll e não cita
    /// dxgi.dll/d3d11.dll/d3d12.dll (jogo Vulkan que não carrega DXGI), usa winmm.dll.
    /// </summary>
    public static string DetectProxy(string gameDir)
    {
        string dir = Normalize(gameDir);
        var exes = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p)).OrderByDescending(f => f.Length).ToList();
        if (exes.Count == 0) return "dxgi.dll";
        byte[] data = File.ReadAllBytes(exes[0].FullName);
        bool vulkan = ContainsName(data, "vulkan-1.dll");
        bool dx = ContainsName(data, "dxgi.dll") || ContainsName(data, "d3d11.dll") || ContainsName(data, "d3d12.dll");
        return vulkan && !dx ? "winmm.dll" : "dxgi.dll";
    }

    internal static bool ContainsName(byte[] data, string name)
    {
        // Nomes de importação aparecem em ASCII e/ou UTF-16LE, em minúsculas na prática; compara sem caixa.
        byte[] lower = Encoding.ASCII.GetBytes(name.ToLowerInvariant());
        if (ContainsAscii(data, lower)) return true;
        byte[] wide = new byte[lower.Length * 2];
        for (int i = 0; i < lower.Length; i++) { wide[i * 2] = lower[i]; wide[i * 2 + 1] = 0; }
        return ContainsWide(data, wide);
    }

    private static bool ContainsAscii(byte[] data, byte[] pattern)
    {
        for (int i = 0; i <= data.Length - pattern.Length; i++)
        {
            int j = 0;
            for (; j < pattern.Length; j++)
            {
                byte b = data[i + j];
                if (b >= 'A' && b <= 'Z') b = (byte)(b + 32);
                if (b != pattern[j]) break;
            }
            if (j == pattern.Length) return true;
        }
        return false;
    }

    private static bool ContainsWide(byte[] data, byte[] pattern)
    {
        int chars = pattern.Length / 2;
        for (int i = 0; i <= data.Length - pattern.Length; i++)
        {
            int j = 0;
            for (; j < chars; j++)
            {
                if (data[i + j * 2 + 1] != 0) break;
                byte lo = data[i + j * 2];
                if (lo >= 'A' && lo <= 'Z') lo = (byte)(lo + 32);
                if (lo != pattern[j * 2]) break;
            }
            if (j == chars) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- utilidades

    private static string Normalize(string dir) => Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string Hash(string path)
        => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.EnumerateFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.EnumerateDirectories(src))
            CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }

    private static AnrRecord? TryReadRecord(string path)
    {
        try { return File.Exists(path) ? ReadRecord(path) : null; }
        catch { return null; }
    }

    private static AnrRecord ReadRecord(string path)
    {
        var r = JsonSerializer.Deserialize<AnrRecord>(File.ReadAllText(path), JsonOpts);
        return r ?? new AnrRecord();
    }

    private static void WriteRecord(string path, AnrRecord info)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(info, JsonOpts), new UTF8Encoding(false));
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private sealed class AnrRecord
    {
        [JsonPropertyName("originals")] public Dictionary<string, string> Originals { get; set; } = new();
        [JsonPropertyName("proxy")] public string? Proxy { get; set; }
        [JsonPropertyName("installed")] public Dictionary<string, string> Installed { get; set; } = new();
        [JsonPropertyName("installed_at")] public string? InstalledAt { get; set; }
    }
}
