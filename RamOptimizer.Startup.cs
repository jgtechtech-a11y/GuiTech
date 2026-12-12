using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace GuiTech;

public enum RamStartupApprovalIssue
{
    None,
    InvalidSnapshot,
    InvalidType,
    InvalidLength,
    InvalidData,
    UnknownState,
    CorruptData,
}

public readonly record struct RamStartupApprovalEvaluation(
    RamStartupEnableState State,
    bool Valid,
    bool MissingValue,
    RamStartupApprovalIssue Issue,
    string? Reason);

/// <summary>
/// Formatos aceitos: REG_BINARY/12 bytes; bytes 1–3 zerados; 02/06 habilitado com sufixo zero;
/// 03/07 desabilitado com FILETIME válido no deslocamento 4. Ausência é um estado distinto.
/// </summary>
public static class RamStartupBinaryFormat
{
    public static RamStartupApprovalEvaluation Evaluate(RamRegistrySnapshot? snapshot)
    {
        if (snapshot == null)
            return Invalid(RamStartupApprovalIssue.InvalidSnapshot, "Não há snapshot da configuração.");
        if (snapshot.ValueExisted && !snapshot.KeyExisted)
            return Invalid(RamStartupApprovalIssue.InvalidSnapshot, "O snapshot informa um valor sem a chave correspondente.");
        if (!snapshot.ValueExisted)
            return new(RamStartupEnableState.Enabled, true, true, RamStartupApprovalIssue.None, null);
        if (!string.Equals(snapshot.Kind, "Binary", StringComparison.Ordinal))
            return Invalid(RamStartupApprovalIssue.InvalidType, "O valor não é REG_BINARY.");
        if (!TryGetBytes(snapshot, out byte[]? data) || data == null)
            return Invalid(RamStartupApprovalIssue.CorruptData, "Os bytes originais não são Base64 válido.");
        if (data.Length != 12)
            return Invalid(RamStartupApprovalIssue.InvalidLength, $"O valor possui {data.Length} bytes; são exigidos 12.");
        if (data[1] != 0 || data[2] != 0 || data[3] != 0)
            return Invalid(RamStartupApprovalIssue.InvalidData, "Os bytes 1–3 não estão zerados.");

        switch (data[0])
        {
            case 0x02:
            case 0x06:
                if (data.Skip(4).Any(b => b != 0))
                    return Invalid(RamStartupApprovalIssue.InvalidData, "O estado habilitado possui sufixo não reconhecido.");
                return new(RamStartupEnableState.Enabled, true, false, RamStartupApprovalIssue.None, null);
            case 0x03:
            case 0x07:
                try { _ = DateTime.FromFileTimeUtc(BitConverter.ToInt64(data, 4)); }
                catch (ArgumentException)
                {
                    return Invalid(RamStartupApprovalIssue.InvalidData, "O estado desabilitado não contém FILETIME válido.");
                }
                return new(RamStartupEnableState.Disabled, true, false, RamStartupApprovalIssue.None, null);
            default:
                return Invalid(RamStartupApprovalIssue.UnknownState, $"O prefixo 0x{data[0]:X2} não é reconhecido.");
        }
    }

    public static RamRegistrySnapshot CreateDisabled(DateTimeOffset now)
    {
        var data = new byte[12];
        data[0] = 0x03;
        BitConverter.GetBytes(now.UtcDateTime.ToFileTimeUtc()).CopyTo(data, 4);
        return new()
        {
            KeyExisted = true,
            ValueExisted = true,
            Kind = "Binary",
            DataBase64 = Convert.ToBase64String(data),
        };
    }

    public static bool TryGetBytes(RamRegistrySnapshot snapshot, out byte[]? data)
    {
        data = null;
        if (!snapshot.ValueExisted || snapshot.DataBase64 == null) return false;
        try
        {
            data = Convert.FromBase64String(snapshot.DataBase64);
            return true;
        }
        catch (FormatException) { return false; }
    }

    public static bool Equal(RamRegistrySnapshot? left, RamRegistrySnapshot? right)
    {
        if (left == null || right == null) return left == right;
        return left.KeyExisted == right.KeyExisted &&
               left.ValueExisted == right.ValueExisted &&
               string.Equals(left.Kind, right.Kind, StringComparison.Ordinal) &&
               string.Equals(left.DataBase64, right.DataBase64, StringComparison.Ordinal);
    }

    public static RamRegistrySnapshot Clone(RamRegistrySnapshot source) => new()
    {
        KeyExisted = source.KeyExisted,
        ValueExisted = source.ValueExisted,
        Kind = source.Kind,
        DataBase64 = source.DataBase64,
    };

    private static RamStartupApprovalEvaluation Invalid(RamStartupApprovalIssue issue, string reason)
        => new(RamStartupEnableState.Unknown, false, false, issue, reason);
}

/// <summary>Identidade canônica e allowlist de escrita. Não usa o nome exibido como identidade.</summary>
public static class RamStartupIdentityRules
{
    public const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunOncePath = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    public const string ApprovedRunPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string ApprovedRun32Path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    public const string ApprovedRunOncePath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\RunOnce";
    public const string ApprovedRunOnce32Path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\RunOnce32";
    public const string ApprovedFolderPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    public static RamStartupIdentity CreateRun(
        RamRegistryHiveKind hive,
        RamRegistryViewKind view,
        RamStartupSourceKind sourceKind,
        string sourceKeyPath,
        string approvalKeyPath,
        string valueName,
        string commandKind,
        string command)
    {
        var source = new RamRegistryLocation { Hive = hive, View = view, KeyPath = sourceKeyPath, ValueName = valueName };
        var approval = new RamRegistryLocation { Hive = hive, View = view, KeyPath = approvalKeyPath, ValueName = valueName };
        string canonical = string.Join('|',
            "RUN", hive, view, sourceKind, sourceKeyPath.ToUpperInvariant(),
            approvalKeyPath.ToUpperInvariant(), valueName.ToUpperInvariant());
        string id = Hash(canonical);
        return new()
        {
            Id = id,
            SourceKind = sourceKind,
            Source = source,
            Approval = approval,
            SourceFingerprint = Hash(id + "|" + commandKind + "|" + command),
        };
    }

    public static RamStartupIdentity CreateFolder(
        bool common,
        string fullPath,
        string approvalValueName,
        string target)
    {
        string normalized = Path.GetFullPath(fullPath);
        var approval = new RamRegistryLocation
        {
            Hive = common ? RamRegistryHiveKind.LocalMachine : RamRegistryHiveKind.CurrentUser,
            View = common ? RamRegistryViewKind.Registry64 : RamRegistryViewKind.Default,
            KeyPath = ApprovedFolderPath,
            ValueName = approvalValueName,
        };
        string id = Hash("FOLDER|" + normalized.ToUpperInvariant() + "|" +
                         (common ? "COMMON" : "USER") + "|" + approvalValueName.ToUpperInvariant());
        return new()
        {
            Id = id,
            SourceKind = common ? RamStartupSourceKind.CommonStartupFolder : RamStartupSourceKind.CurrentUserStartupFolder,
            Approval = approval,
            StartupFilePath = normalized,
            SourceFingerprint = Hash(id + "|" + target),
        };
    }

    public static bool IsWritableApproval(RamRegistryLocation? location)
        => location != null && location.Hive == RamRegistryHiveKind.CurrentUser &&
           location.View == RamRegistryViewKind.Default &&
           string.Equals(location.KeyPath, ApprovedRunPath, StringComparison.OrdinalIgnoreCase);

    public static bool SameIdentity(RamStartupIdentity? expected, RamStartupIdentity? current)
    {
        if (expected == null || current == null) return false;
        return string.Equals(expected.Id, current.Id, StringComparison.OrdinalIgnoreCase) &&
               expected.SourceKind == current.SourceKind &&
               string.Equals(expected.SourceFingerprint, current.SourceFingerprint, StringComparison.Ordinal) &&
               string.Equals(expected.StartupFilePath, current.StartupFilePath, StringComparison.OrdinalIgnoreCase) &&
               SameLocation(expected.Source, current.Source) && SameLocation(expected.Approval, current.Approval);
    }

    public static string ApprovalKey(RamRegistryLocation location)
        => string.Join('|', location.Hive, location.View,
            location.KeyPath.ToUpperInvariant(), location.ValueName.ToUpperInvariant());

    private static bool SameLocation(RamRegistryLocation? left, RamRegistryLocation? right)
    {
        if (left == null || right == null) return left == right;
        return left.Hive == right.Hive && left.View == right.View &&
               string.Equals(left.KeyPath, right.KeyPath, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(left.ValueName, right.ValueName, StringComparison.OrdinalIgnoreCase);
    }

    public static string Hash(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>Leitura e escrita estritamente limitada a HKCU StartupApproved\Run.</summary>
public sealed class WindowsRamRegistry : IRamRegistry
{
    public IReadOnlyList<RamRegistryValueInfo> ReadValues(
        RamRegistryHiveKind hive, RamRegistryViewKind view, string keyPath)
    {
        using var root = RegistryKey.OpenBaseKey(Hive(hive), View(view));
        using var key = root.OpenSubKey(keyPath);
        if (key == null) return Array.Empty<RamRegistryValueInfo>();

        var result = new List<RamRegistryValueInfo>();
        foreach (string name in key.GetValueNames())
        {
            var kind = key.GetValueKind(name);
            object? raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            result.Add(new RamRegistryValueInfo
            {
                Name = name,
                Kind = kind.ToString(),
                StringValue = kind is RegistryValueKind.String or RegistryValueKind.ExpandString ? raw as string : null,
            });
        }
        return result;
    }

    public RamRegistrySnapshot Read(RamRegistryLocation location)
    {
        using var root = RegistryKey.OpenBaseKey(Hive(location.Hive), View(location.View));
        using var key = root.OpenSubKey(location.KeyPath);
        if (key == null) return new() { KeyExisted = false, ValueExisted = false };

        string? actualName = key.GetValueNames().FirstOrDefault(
            name => string.Equals(name, location.ValueName, StringComparison.OrdinalIgnoreCase));
        if (actualName == null) return new() { KeyExisted = true, ValueExisted = false };

        var kind = key.GetValueKind(actualName);
        object? raw = key.GetValue(actualName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new()
        {
            KeyExisted = true,
            ValueExisted = true,
            Kind = kind.ToString(),
            DataBase64 = raw is byte[] bytes ? Convert.ToBase64String(bytes) : null,
        };
    }

    public void WriteBinary(RamRegistryLocation location, byte[] data)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Escrever no Registro");
        EnsureWritable(location);
        if (data == null || data.Length != 12) throw new ArgumentException("StartupApproved exige exatamente 12 bytes.", nameof(data));
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        using var key = root.CreateSubKey(location.KeyPath, writable: true)
            ?? throw new InvalidOperationException("Não foi possível abrir a chave StartupApproved.");
        key.SetValue(location.ValueName, data, RegistryValueKind.Binary);
    }

    public void DeleteValue(RamRegistryLocation location)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Excluir valores do Registro");
        EnsureWritable(location);
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        using var key = root.OpenSubKey(location.KeyPath, writable: true);
        key?.DeleteValue(location.ValueName, throwOnMissingValue: false);
    }

    public void DeleteKeyIfEmpty(RamRegistryLocation location)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Excluir chaves do Registro");
        EnsureWritable(location);
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        using (var key = root.OpenSubKey(location.KeyPath, writable: true))
        {
            if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0) return;
        }

        int cut = location.KeyPath.LastIndexOf('\\');
        if (cut <= 0 || cut == location.KeyPath.Length - 1) return;
        using var parent = root.OpenSubKey(location.KeyPath[..cut], writable: true);
        parent?.DeleteSubKey(location.KeyPath[(cut + 1)..], false);
    }

    private static void EnsureWritable(RamRegistryLocation location)
    {
        if (!RamStartupIdentityRules.IsWritableApproval(location))
            throw new UnauthorizedAccessException("A escrita é permitida somente em HKCU StartupApproved\\Run.");
    }

    private static RegistryHive Hive(RamRegistryHiveKind hive) => hive switch
    {
        RamRegistryHiveKind.CurrentUser => RegistryHive.CurrentUser,
        RamRegistryHiveKind.LocalMachine => RegistryHive.LocalMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(hive)),
    };

    private static RegistryView View(RamRegistryViewKind view) => view switch
    {
        RamRegistryViewKind.Default => RegistryView.Default,
        RamRegistryViewKind.Registry32 => RegistryView.Registry32,
        RamRegistryViewKind.Registry64 => RegistryView.Registry64,
        _ => throw new ArgumentOutOfRangeException(nameof(view)),
    };
}

internal sealed class RamStartupFileInfo
{
    public string FullPath { get; set; } = "";
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}

internal interface IRamStartupFileInventory
{
    IReadOnlyList<RamStartupFileInfo> Read(bool common);
}

/// <summary>Somente lê nomes e destinos dos atalhos; nunca executa arquivos encontrados.</summary>
internal sealed class WindowsStartupFileInventory : IRamStartupFileInventory
{
    public IReadOnlyList<RamStartupFileInfo> Read(bool common)
    {
        string folder = Environment.GetFolderPath(common ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return Array.Empty<RamStartupFileInfo>();

        var result = new List<RamStartupFileInfo>();
        foreach (string path in Directory.GetFiles(folder, "*.lnk"))
        {
            result.Add(new RamStartupFileInfo
            {
                FullPath = Path.GetFullPath(path),
                Name = Path.GetFileName(path),
                Target = ReadShortcut(path),
            });
        }
        return result;
    }

    private static string ReadShortcut(string path)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return "";
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(path);
            string target = shortcut.TargetPath;
            string args = shortcut.Arguments;
            return string.IsNullOrWhiteSpace(args) ? target : $"{target} {args}";
        }
        catch { return ""; }
    }
}

/// <summary>Inventário completo para consulta; somente HKCU Run íntegro pode se tornar gerenciável.</summary>
public sealed class WindowsRamStartupInventory : IRamStartupInventory
{
    private sealed record RegistrySource(
        RamRegistryHiveKind Hive,
        RamRegistryViewKind View,
        RamStartupSourceKind Kind,
        string KeyPath,
        string ApprovalPath,
        string Label,
        bool Manageable);

    private static readonly RegistrySource[] Sources =
    {
        new(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupSourceKind.CurrentUserRun,
            RamStartupIdentityRules.RunPath, RamStartupIdentityRules.ApprovedRunPath, "Registro · usuário · Run", true),
        new(RamRegistryHiveKind.CurrentUser, RamRegistryViewKind.Default, RamStartupSourceKind.CurrentUserRunOnce,
            RamStartupIdentityRules.RunOncePath, RamStartupIdentityRules.ApprovedRunOncePath, "Registro · usuário · RunOnce", false),
        new(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry64, RamStartupSourceKind.MachineRun,
            RamStartupIdentityRules.RunPath, RamStartupIdentityRules.ApprovedRunPath, "Registro · máquina · Run (64 bits)", false),
        new(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry32, RamStartupSourceKind.MachineRun32,
            RamStartupIdentityRules.RunPath, RamStartupIdentityRules.ApprovedRun32Path, "Registro · máquina · Run (32 bits)", false),
        new(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry64, RamStartupSourceKind.MachineRunOnce,
            RamStartupIdentityRules.RunOncePath, RamStartupIdentityRules.ApprovedRunOncePath, "Registro · máquina · RunOnce (64 bits)", false),
        new(RamRegistryHiveKind.LocalMachine, RamRegistryViewKind.Registry32, RamStartupSourceKind.MachineRunOnce32,
            RamStartupIdentityRules.RunOncePath, RamStartupIdentityRules.ApprovedRunOnce32Path, "Registro · máquina · RunOnce (32 bits)", false),
    };

    private readonly IRamRegistry _registry;
    private readonly IRamStartupFileInventory _files;

    public WindowsRamStartupInventory() : this(new WindowsRamRegistry(), new WindowsStartupFileInventory()) { }
    internal WindowsRamStartupInventory(IRamRegistry registry, IRamStartupFileInventory files)
    {
        _registry = registry;
        _files = files;
    }

    public IReadOnlyList<RamStartupItem> List()
    {
        var items = new List<RamStartupItem>();
        foreach (var source in Sources) ReadRegistrySource(source, items);
        ReadFolders(common: false, items);
        ReadFolders(common: true, items);
        MarkDuplicates(items);
        return items.OrderBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void ReadRegistrySource(RegistrySource source, List<RamStartupItem> items)
    {
        IReadOnlyList<RamRegistryValueInfo> values;
        try { values = _registry.ReadValues(source.Hive, source.View, source.KeyPath); }
        catch (Exception ex)
        {
            items.Add(SourceError(source.Label, source.KeyPath, ex));
            return;
        }

        foreach (var value in values)
        {
            var identity = RamStartupIdentityRules.CreateRun(source.Hive, source.View, source.Kind,
                source.KeyPath, source.ApprovalPath, value.Name, value.Kind, value.StringValue ?? "");
            var item = new RamStartupItem
            {
                Identity = identity,
                DisplayName = string.IsNullOrWhiteSpace(value.Name) ? "(entrada sem nome)" : value.Name,
                Detail = source.Label,
                Command = value.StringValue ?? "",
            };

            bool sourceValid = !string.IsNullOrWhiteSpace(value.Name) &&
                               value.Kind is "String" or "ExpandString" &&
                               !string.IsNullOrWhiteSpace(value.StringValue);
            try { item.ApprovalSnapshot = _registry.Read(identity.Approval); }
            catch (Exception ex)
            {
                item.Status = RamStartupItemStatus.AccessDenied;
                item.IneligibilityReason = "Não foi possível ler StartupApproved: " + ex.Message;
                items.Add(item);
                continue;
            }

            EvaluateItem(item, source.Manageable && RamStartupIdentityRules.IsWritableApproval(identity.Approval),
                sourceValid, source.Manageable ? null : "Esta fonte permanece somente para consulta nesta etapa.");
            items.Add(item);
        }
    }

    private void ReadFolders(bool common, List<RamStartupItem> items)
    {
        IReadOnlyList<RamStartupFileInfo> files;
        string label = common ? "Pasta Startup · todos os usuários" : "Pasta Startup · usuário";
        try { files = _files.Read(common); }
        catch (Exception ex)
        {
            items.Add(SourceError(label, common ? "CommonStartup" : "Startup", ex));
            return;
        }

        foreach (var file in files)
        {
            var identity = RamStartupIdentityRules.CreateFolder(common, file.FullPath, file.Name, file.Target);
            var item = new RamStartupItem
            {
                Identity = identity,
                DisplayName = Path.GetFileNameWithoutExtension(file.Name),
                Detail = label,
                Command = file.Target,
            };
            try { item.ApprovalSnapshot = _registry.Read(identity.Approval); }
            catch (Exception ex)
            {
                item.Status = RamStartupItemStatus.AccessDenied;
                item.IneligibilityReason = ex.Message;
                items.Add(item);
                continue;
            }
            EvaluateItem(item, manageable: false, sourceValid: !string.IsNullOrWhiteSpace(file.Target),
                "Pastas Startup permanecem somente para consulta nesta etapa.");
            items.Add(item);
        }
    }

    private static void EvaluateItem(RamStartupItem item, bool manageable, bool sourceValid, string? readOnlyReason)
    {
        var evaluation = RamStartupBinaryFormat.Evaluate(item.ApprovalSnapshot);
        item.EnableState = evaluation.Valid ? evaluation.State : RamStartupEnableState.Unknown;

        if (!sourceValid)
        {
            item.Status = RamStartupItemStatus.InvalidData;
            item.IneligibilityReason = "A origem não possui nome, tipo ou comando/destino válido.";
        }
        else if (!evaluation.Valid)
        {
            item.Status = evaluation.Issue == RamStartupApprovalIssue.UnknownState
                ? RamStartupItemStatus.Unknown : RamStartupItemStatus.InvalidData;
            item.IneligibilityReason = evaluation.Reason;
        }
        else if (evaluation.State == RamStartupEnableState.Disabled)
        {
            item.Status = RamStartupItemStatus.AlreadyDisabled;
            item.IneligibilityReason = "A entrada já está desativada.";
        }
        else if (manageable)
        {
            item.Status = RamStartupItemStatus.Manageable;
            item.Eligible = true;
            item.IneligibilityReason = null;
        }
        else
        {
            item.Status = RamStartupItemStatus.ReadOnly;
            item.IneligibilityReason = readOnlyReason ?? "Somente leitura.";
        }
    }

    private static void MarkDuplicates(List<RamStartupItem> items)
    {
        foreach (var group in items.Where(i => i.Identity != null && !string.IsNullOrWhiteSpace(i.Identity.Id))
                     .GroupBy(i => i.Identity.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            foreach (var item in group) MarkAmbiguous(item, "Identidade duplicada ou ambígua.");

        foreach (var group in items.Where(i => i.Eligible)
                     .GroupBy(i => RamStartupIdentityRules.ApprovalKey(i.Identity.Approval))
                     .Where(g => g.Count() > 1))
            foreach (var item in group) MarkAmbiguous(item, "Mais de uma origem aponta para o mesmo valor StartupApproved.");
    }

    private static void MarkAmbiguous(RamStartupItem item, string reason)
    {
        item.Status = RamStartupItemStatus.Ambiguous;
        item.Eligible = false;
        item.IneligibilityReason = reason;
    }

    private static RamStartupItem SourceError(string label, string path, Exception ex)
        => new()
        {
            Identity = new RamStartupIdentity
            {
                Id = RamStartupIdentityRules.Hash("SOURCE-ERROR|" + label + "|" + path),
                SourceFingerprint = "source-error",
            },
            DisplayName = label + " — fonte indisponível",
            Detail = path,
            Status = RamStartupItemStatus.AccessDenied,
            EnableState = RamStartupEnableState.Unknown,
            IneligibilityReason = ex.Message,
        };
}
