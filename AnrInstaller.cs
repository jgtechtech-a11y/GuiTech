using System.Diagnostics;
using System.Globalization;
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

/// <summary>Ajustes do arquivo nr_fg.ini (frame generation do ANR FG).</summary>
public sealed record AnrTuning(int MaxGenerated, int SceneCut, string Path, double NitsPerUnit)
{
    public static AnrTuning Default => new(5, 1, "auto", 80);
}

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

        // Mantém os ajustes que o usuário já fez (nr_fg.ini e OptiScaler.ini).
        // Sobrescrever o OptiScaler.ini apagava a combinação FGInput/FGOutput necessária
        // em jogos sem DLSS-G nativo e fazia o menu do Insert mostrar tudo "none".
        string ini = Path.Combine(newDir, "dlssg", "nr_fg.ini");
        byte[]? keep = File.Exists(ini) ? File.ReadAllBytes(ini) : null;
        string optiIniPath = Path.Combine(game, "OptiScaler.ini");
        byte[]? keepOptiIni = previous != null && File.Exists(optiIniPath) ? File.ReadAllBytes(optiIniPath) : null;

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
        if (keepOptiIni != null) File.WriteAllBytes(optiIniPath, keepOptiIni);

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

    // ---------------------------------------------------------------- ativar / desativar (jogo puro)

    /// <summary>Pasta no cache do GuiTech onde ficam os ajustes enquanto o ANR está desativado.</summary>
    public static string SavedSettingsDirectory(string gameDir)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(gameDir).ToLowerInvariant())))
            .ToLowerInvariant()[..16];
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GuiTech", "anr", "saved", key);
    }

    /// <summary>True quando há ajustes salvos para reativar o ANR FG nesta pasta de jogo.</summary>
    public static bool HasSavedSettings(string gameDir)
        => File.Exists(Path.Combine(GuiTechTestIsolation.ResolveWritableDirectory(SavedSettingsDirectory(gameDir), "anr"), "OptiScaler.ini"));

    /// <summary>
    /// Desativa (false) = remove o proxy, o OptiScaler.ini e a pasta OptiScaler, deixando o jogo 100% puro,
    /// mas guarda os ajustes (OptiScaler.ini, nr_fg.ini e proxy) no cache do GuiTech.
    /// Reativa (true) = reinstala o pacote e restaura exatamente os ajustes salvos.
    /// </summary>
    public static void SetActive(string gameDir, bool active)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked(active ? "Ativar ANR FG" : "Desativar ANR FG");
        string game = Normalize(gameDir);
        string saved = GuiTechTestIsolation.ResolveWritableDirectory(SavedSettingsDirectory(game), "anr");
        var info = Inspect(game);

        if (active)
        {
            if (info.State == AnrInstallState.Installed) return;
            string proxyFile = Path.Combine(saved, "proxy.txt");
            string? proxy = File.Exists(proxyFile) ? File.ReadAllText(proxyFile).Trim() : null;
            string optiSaved = Path.Combine(saved, "OptiScaler.ini");
            string tuningSaved = Path.Combine(saved, "nr_fg.ini");

            InstallFromEmbedded(game, proxy);

            if (File.Exists(optiSaved))
            {
                string optiIni = Path.Combine(game, "OptiScaler.ini");
                File.Copy(optiSaved, optiIni, true);
                // Se a desativação anterior veio da versão antiga (Enabled=false), reativa de verdade.
                OptiScalerConfig.SetEnabled(game, true);
                string recordPath = Path.Combine(game, "OptiScaler", RecordName);
                var rec = TryReadRecord(recordPath);
                if (rec != null)
                {
                    rec.Installed["OptiScaler.ini"] = Hash(optiIni);
                    WriteRecord(recordPath, rec);
                }
            }
            if (File.Exists(tuningSaved)) File.Copy(tuningSaved, TuningPath(game), true);
        }
        else
        {
            if (info.State != AnrInstallState.Installed) return;
            Directory.CreateDirectory(saved);
            string optiIni = Path.Combine(game, "OptiScaler.ini");
            if (File.Exists(optiIni)) File.Copy(optiIni, Path.Combine(saved, "OptiScaler.ini"), true);
            string tuning = TuningPath(game);
            if (File.Exists(tuning)) File.Copy(tuning, Path.Combine(saved, "nr_fg.ini"), true);
            var rec = TryReadRecord(Path.Combine(game, "OptiScaler", RecordName));
            File.WriteAllText(Path.Combine(saved, "proxy.txt"), rec?.Proxy ?? "dxgi.dll", Encoding.ASCII);
            Uninstall(game);
        }
    }

    // ---------------------------------------------------------------- ajustes do nr_fg.ini

    /// <summary>Valores aceitos para a chave path (ordem do comentário do pacote oficial).</summary>
    public static readonly string[] AllowedPaths = { "auto", "coopmat", "packed", "dp4a", "portable", "portable-linalg", "portable-xmx" };
    public const int MinMaxGenerated = 1, MaxMaxGenerated = 5;
    public const double MinNits = 1, MaxNits = 10000;

    public static string TuningPath(string gameDir)
        => System.IO.Path.Combine(Normalize(gameDir), "OptiScaler", "custom", "Apex Neural Rendering FG", "dlssg", "nr_fg.ini");

    /// <summary>Lê os ajustes do nr_fg.ini; null quando o ANR não está instalado (arquivo ausente).</summary>
    public static AnrTuning? ReadTuning(string gameDir)
    {
        string path = TuningPath(gameDir);
        if (!File.Exists(path)) return null;
        var map = ReadIni(path);
        int maxGen = map.TryGetValue("max_generated", out var mg) &&
                     int.TryParse(mg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mgv)
            ? Math.Clamp(mgv, MinMaxGenerated, MaxMaxGenerated) : AnrTuning.Default.MaxGenerated;
        int scene = map.TryGetValue("scene_cut", out var sc) &&
                    int.TryParse(sc, NumberStyles.Integer, CultureInfo.InvariantCulture, out var scv)
            ? (scv != 0 ? 1 : 0) : AnrTuning.Default.SceneCut;
        string calc = map.TryGetValue("path", out var pv) &&
                      AllowedPaths.Contains(pv, StringComparer.OrdinalIgnoreCase)
            ? pv.ToLowerInvariant() : AnrTuning.Default.Path;
        double nits = map.TryGetValue("nits_per_unit", out var nv) &&
                      double.TryParse(nv, NumberStyles.Float, CultureInfo.InvariantCulture, out var nvv) &&
                      nvv >= MinNits && nvv <= MaxNits
            ? nvv : AnrTuning.Default.NitsPerUnit;
        return new AnrTuning(maxGen, scene, calc, nits);
    }

    /// <summary>Grava os quatro ajustes no nr_fg.ini preservando comentários e as demais chaves.</summary>
    public static void WriteTuning(string gameDir, AnrTuning tuning)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Editar ajustes do ANR FG");
        if (tuning.MaxGenerated < MinMaxGenerated || tuning.MaxGenerated > MaxMaxGenerated)
            throw new ArgumentOutOfRangeException(nameof(tuning), $"max_generated deve ficar entre {MinMaxGenerated} e {MaxMaxGenerated}.");
        if (tuning.SceneCut is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(tuning), "scene_cut deve ser 0 ou 1.");
        if (!AllowedPaths.Contains(tuning.Path, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"path inválido: {tuning.Path}. Use {string.Join(", ", AllowedPaths)}.", nameof(tuning));
        if (double.IsNaN(tuning.NitsPerUnit) || double.IsInfinity(tuning.NitsPerUnit) ||
            tuning.NitsPerUnit < MinNits || tuning.NitsPerUnit > MaxNits)
            throw new ArgumentOutOfRangeException(nameof(tuning), $"nits_per_unit deve ficar entre {MinNits} e {MaxNits}.");

        string path = TuningPath(gameDir);
        if (!File.Exists(path))
            throw new InvalidOperationException("nr_fg.ini não encontrado. Instale o ANR FG antes de ajustar.");

        var lines = File.ReadAllLines(path).ToList();
        SetIniValue(lines, "max_generated", tuning.MaxGenerated.ToString(CultureInfo.InvariantCulture));
        SetIniValue(lines, "scene_cut", tuning.SceneCut == 1 ? "1" : "0");
        SetIniValue(lines, "path", tuning.Path.ToLowerInvariant());
        SetIniValue(lines, "nits_per_unit", tuning.NitsPerUnit.ToString("0.###", CultureInfo.InvariantCulture));
        File.WriteAllLines(path, lines);
    }

    private static Dictionary<string, string> ReadIni(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();
            int cut = value.IndexOfAny(new[] { ';', '#' });
            if (cut >= 0) value = value[..cut].Trim();
            map[key] = value;
        }
        return map;
    }

    private static void SetIniValue(List<string> lines, string key, string value)
    {
        bool found = false;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].TrimStart();
            if (t.Length == 0 || t[0] == ';' || t[0] == '#') continue;
            int eq = t.IndexOf('=');
            if (eq <= 0 || !t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            lines[i] = $"{key} = {value}";
            found = true;
        }
        if (!found) lines.Add($"{key} = {value}");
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
