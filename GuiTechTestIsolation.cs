using System.IO;

namespace GuiTech;

/// <summary>
/// Contenção do modo --teste. O modo normal não altera validações nem comportamento.
/// No modo teste, GUITECH_DATA_DIR é obrigatório e precisa ser uma subpasta real do TEMP,
/// sem reparse points que possam redirecionar escritas para fora do isolamento.
/// </summary>
public static class GuiTechTestIsolation
{
    public static bool IsTestMode { get; private set; }
    public static string? DataDirectory { get; private set; }

    /// <summary>Inicializa antes de qualquer leitura/gravação de configurações ou criação da janela.</summary>
    public static void Initialize(bool testMode)
    {
        IsTestMode = false;
        DataDirectory = null;
        if (!testMode) return;

        string validated = ValidateDataDirectory(
            Environment.GetEnvironmentVariable(AppSettings.DataDirectoryEnvironmentVariable),
            Path.GetTempPath());
        Directory.CreateDirectory(validated);
        DataDirectory = validated;
        IsTestMode = true;
    }

    /// <summary>Falha antes de uma escrita fora do diretório de teste. No modo normal é um no-op.</summary>
    public static void EnsureWritablePath(string path)
    {
        if (!IsTestMode) return;
        if (DataDirectory == null) throw new InvalidOperationException("O isolamento do modo teste não foi inicializado.");
        EnsureContainedPath(DataDirectory, path);
    }

    /// <summary>Resolve um diretório gravável; no modo normal devolve o caminho original.</summary>
    public static string ResolveWritableDirectory(string defaultDirectory, string isolatedSubdirectory)
    {
        if (!IsTestMode) return defaultDirectory;
        if (DataDirectory == null) throw new InvalidOperationException("O isolamento do modo teste não foi inicializado.");
        string candidate = Path.Combine(DataDirectory, isolatedSubdirectory);
        EnsureContainedPath(DataDirectory, candidate);
        return candidate;
    }

    /// <summary>Bloqueia Registro, tarefas, hardware e outras operações persistentes no modo teste.</summary>
    public static void ThrowIfPersistentOperationBlocked(string operation)
    {
        if (IsTestMode)
            throw new InvalidOperationException($"{operation} está bloqueado no modo --teste de isolamento.");
    }

    internal static bool PersistentOperationsAllowed(bool testMode) => !testMode;

    internal static string ValidateDataDirectory(string? directory, string temporaryRoot)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException($"No modo --teste, defina {AppSettings.DataDirectoryEnvironmentVariable} como uma subpasta do TEMP.");
        string root = Path.GetFullPath(temporaryRoot);
        string candidate = Path.GetFullPath(directory);
        if (PathsEqual(root, candidate))
            throw new InvalidOperationException("O diretório de teste precisa ser uma subpasta do TEMP, não a raiz.");
        EnsureContainedPath(root, candidate);
        return candidate;
    }

    internal static void EnsureContainedPath(string rootDirectory, string path)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory)) throw new ArgumentException("Raiz não informada.", nameof(rootDirectory));
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Caminho não informado.", nameof(path));

        string root = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(path);
        if (PathsEqual(root, candidate))
        {
            if (IsReparsePoint(root)) throw new InvalidOperationException("A raiz do isolamento não pode ser um reparse point.");
            return;
        }
        string prefix = root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException($"Caminho fora do isolamento de teste: {candidate}");

        EnsureNoReparsePoints(root, candidate);
    }

    private static void EnsureNoReparsePoints(string root, string candidate)
    {
        if (IsReparsePoint(root))
            throw new InvalidOperationException("A raiz do isolamento não pode ser um reparse point.");

        string relative = Path.GetRelativePath(root, candidate);
        if (relative == "." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("O caminho tenta escapar do diretório de teste.");

        string current = root;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (string.IsNullOrWhiteSpace(part)) continue;
            current = Path.Combine(current, part);
            if (IsReparsePoint(current))
                throw new InvalidOperationException($"Reparse point não permitido no caminho de teste: {current}");
        }
    }

    private static bool IsReparsePoint(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return false;
        return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(
            Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
