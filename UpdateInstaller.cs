using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace GuiTech;

/// <summary>
/// Atualização em um clique: baixa o Setup publicado na release, confere o SHA-256 contra o
/// SHA256SUMS.txt da mesma release e devolve o caminho do arquivo para executar.
/// Toda a decisão (nome do arquivo, leitura da lista de hashes) fica em funções puras,
/// para poder ser testada sem rede.
/// </summary>
public static class UpdateInstaller
{
    /// <summary>Arquivo de conferência publicado junto com a release.</summary>
    public const string SumsAsset = "SHA256SUMS.txt";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(10),
        DefaultRequestHeaders = { { "User-Agent", "GuiTech-UpdateChecker" } },
    };

    /// <summary>"0.25.16" ou "v0.25.16" → "v0.25.16".</summary>
    public static string Tag(string version) =>
        "v" + (version ?? "").Trim().TrimStart('v', 'V');

    /// <summary>"v0.25.16" → "GuiTech-Setup-0.25.16.exe" (o nome que o CI publica).</summary>
    public static string AssetName(string version) =>
        "GuiTech-Setup-" + (version ?? "").Trim().TrimStart('v', 'V') + ".exe";

    /// <summary>
    /// Lê a versão interna do produto de um executável (ex.: "0.25.19.5").
    /// Devolve null quando não é possível ler (arquivo inexistente, não é um PE válido, etc.).
    /// Usado para validar que o instalador baixado realmente corresponde à versão esperada,
    /// evitando que um instalador com nome antigo ou versão antiga seja executado.
    /// </summary>
    public static string? InternalVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var pv = FileVersionInfo.GetVersionInfo(path).ProductVersion;
            if (string.IsNullOrWhiteSpace(pv)) return null;
            return pv.Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Procura o hash de um arquivo no texto do SHA256SUMS.txt. Aceita as linhas no formato
    /// "HASH  arquivo" (sha256sum) e "HASH *arquivo" (sha256sum -b).
    /// </summary>
    public static string? FindHash(string? sums, string fileName)
    {
        foreach (string raw in (sums ?? "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 66) continue;   // 64 do hash + separador + algo
            int sep = line.IndexOfAny(new[] { ' ', '\t' });
            if (sep <= 0) continue;
            string hash = line[..sep];
            string name = line[sep..].Trim().TrimStart('*');
            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase)) return hash.Trim().ToUpperInvariant();
        }
        return null;
    }

    /// <summary>URL do arquivo dentro da release.</summary>
    public static string AssetUrl(string version, string asset) =>
        $"https://github.com/{UpdateChecker.Repo}/releases/download/{Tag(version)}/{asset}";

    /// <summary>
    /// True quando o programa está rodando de uma instalação feita pelo Setup (a pasta tem o
    /// desinstalador do Inno). Versão portátil/arquivo único devolve false: baixar o Setup
    /// instalaria uma cópia nova em Program Files, então lá o botão abre a release no navegador.
    /// </summary>
    public static bool IsInstalled(string? folder = null) =>
        File.Exists(Path.Combine(folder ?? AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>
    /// Apaga instaladores de versões anteriores baixados para a pasta de atualização (o novo é
    /// mantido). Sem isso, cada versão deixaria ~60 MB em %TEMP% para sempre.
    /// </summary>
    public static void CleanupOldSetups(string folder, string keep)
    {
        try
        {
            foreach (string old in Directory.EnumerateFiles(folder, "GuiTech-Setup-*.exe"))
            {
                if (Path.GetFileName(old).Equals(keep, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(old); } catch { /* em uso por um instalador aberto: fica para a próxima */ }
            }
        }
        catch { /* pasta inexistente ou sem permissão: nada a limpar */ }
    }

    /// <summary>
    /// Baixa o Setup da versão indicada, confere o SHA-256 e devolve o caminho local.
    /// Lança <see cref="InvalidOperationException"/> quando a release não tem o instalador
    /// (versões antigas) ou quando a versão interna do instalador não confere com a
    /// versão esperada; lança <see cref="InvalidDataException"/> quando o arquivo não confere.
    /// </summary>
    public static async Task<string> DownloadSetupAsync(
        string version, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        // Normaliza a versão (aceita "v0.25.19.7" ou "0.25.19.7") para comparar com a
        // versão interna lida do instalador, que nunca traz o prefixo 'v'.
        string cleanVersion = (version ?? "").Trim().TrimStart('v', 'V');
        string asset = AssetName(cleanVersion);

        string sums;
        try
        {
            sums = await Http.GetStringAsync(AssetUrl(cleanVersion, SumsAsset), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException(
                "Não consegui baixar a lista de conferência (SHA256SUMS.txt) desta versão.", ex);
        }

        // Tenta encontrar o asset pelo nome exato primeiro. Se não encontrar (ex.: release antiga
        // publicada com nome diferente do padrão), procura por qualquer arquivo
        // "GuiTech-Setup-*.exe" publicado na release.
        string? expectedHash = FindHash(sums, asset);
        string? actualAsset = asset;
        if (expectedHash == null)
        {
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
                    expectedHash = line[..sep].Trim().ToUpperInvariant();
                    actualAsset = name;
                    break;
                }
            }
        }

        if (expectedHash == null)
            throw new InvalidOperationException(
                $"A release {Tag(cleanVersion)} não publicou o instalador {asset}.");

        string folder = GuiTechTestIsolation.ResolveWritableDirectory(
            Path.Combine(Path.GetTempPath(), "GuiTech-update"), "update");
        GuiTechTestIsolation.EnsureWritablePath(folder);
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, actualAsset);
        CleanupOldSetups(folder, actualAsset);

        using (var resp = await Http.GetAsync(AssetUrl(cleanVersion, actualAsset), HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"O download falhou (HTTP {(int)resp.StatusCode}).");

            long total = resp.Content.Headers.ContentLength ?? 0;
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(target);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report(Math.Min(1.0, (double)done / total));
            }
        }

        string actual = await HashFileAsync(target, ct);
        if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(target); } catch { /* fica para a limpeza do %TEMP% */ }
            throw new InvalidDataException(
                "O arquivo baixado não confere com o SHA-256 publicado. Tente de novo ou use o navegador.");
        }

        // Valida a versão interna do instalador antes de devolvê-lo. Um instalador com nome
        // antigo (ex.: GuiTech-Setup-0.25.19.4.exe publicado na release 0.25.19.5) ou com
        // versão interna diferente da esperada não é aceito: nunca executamos arbitrariamente
        // qualquer EXE da release.
        string? instalada = InternalVersion(target);
        if (string.IsNullOrEmpty(instalada) ||
            !string.Equals(instalada, cleanVersion, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(target); } catch { /* fica para a limpeza do %TEMP% */ }
            throw new InvalidOperationException(
                $"O instalador publicado na release {Tag(cleanVersion)} tem versão interna " +
                $"{(instalada ?? "<indeterminada>")}, esperada {cleanVersion}. " +
                "Atualização cancelada para evitar instalar uma versão incorreta.");
        }

        progress?.Report(1);
        return target;
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(await sha.ComputeHashAsync(stream, ct));
    }
}
