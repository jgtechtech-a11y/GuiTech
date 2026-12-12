using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace GuiTech;

/// <summary>
/// Estado original de um valor do Registro antes de um ajuste do debloat: se a chave existia,
/// se o valor existia, o tipo e o conteúdo. É o que permite desfazer sem inventar padrões fixos.
/// </summary>
public sealed record DebloatValueSnapshot(
    string Hive, string Path, string Name,
    bool KeyExisted, bool ValueExisted, string? Kind, string? Data)
{
    /// <summary>O valor tinha um tipo que sabemos gravar de volta?</summary>
    public bool Restorable => !ValueExisted || Kind is "DWord" or "QWord" or "String" or "ExpandString" or "MultiString" or "Binary";
}

/// <summary>
/// Snapshots dos ajustes do debloat, gravados em %APPDATA%\GuiTech\debloat-backup.json para o
/// desfazer continuar exato mesmo depois de reabrir o programa. A captura é somente leitura e
/// nunca sobrescreve um snapshot já existente (o original é sempre o da primeira aplicação).
/// </summary>
public static class DebloatBackup
{
    private static string FilePath => Path.Combine(AppSettings.Folder, "debloat-backup.json");

    private static readonly object Gate = new();

    // ------------------------------------------------------------------ captura (só leitura)

    /// <summary>Lê o estado atual de um valor sem alterar nada.</summary>
    public static DebloatValueSnapshot Snapshot(RegistryKey hive, string path, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            if (key == null) return new(hive.Name, path, name, false, false, null, null);

            object? value = key.GetValue(name);
            if (value == null) return new(hive.Name, path, name, true, false, null, null);

            var kind = key.GetValueKind(name);
            string? data = kind switch
            {
                RegistryValueKind.DWord => ((int)value).ToString(CultureInfo.InvariantCulture),
                RegistryValueKind.QWord => ((long)value).ToString(CultureInfo.InvariantCulture),
                RegistryValueKind.String or RegistryValueKind.ExpandString => value as string,
                RegistryValueKind.MultiString => JsonSerializer.Serialize(value as string[] ?? Array.Empty<string>()),
                RegistryValueKind.Binary => Convert.ToBase64String(value as byte[] ?? Array.Empty<byte>()),
                _ => null, // tipo fora do catálogo: o desfazer avisa em vez de adivinhar
            };
            return new(hive.Name, path, name, true, true, kind.ToString(), data);
        }
        catch (Exception ex)
        {
            return new(hive.Name, path, name, false, false, "Erro", ex.Message);
        }
    }

    // ------------------------------------------------------------------ persistência

    private static Dictionary<string, List<DebloatValueSnapshot>> LoadAll()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, List<DebloatValueSnapshot>>>(File.ReadAllText(FilePath))
                       ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    private static void SaveAll(Dictionary<string, List<DebloatValueSnapshot>> all)
    {
        GuiTechTestIsolation.EnsureWritablePath(FilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Guarda o estado original dos valores de um item, se ainda não houver snapshot dele.</summary>
    public static void Capture(string itemId, IEnumerable<(RegistryKey Hive, string Path, string Name)> values)
    {
        lock (Gate)
        {
            try
            {
                var all = LoadAll();
                if (all.ContainsKey(itemId)) return; // o original já está guardado
                all[itemId] = values.Select(v => Snapshot(v.Hive, v.Path, v.Name)).ToList();
                SaveAll(all);
            }
            catch { /* sem disco não há snapshot: o desfazer cai no comportamento antigo e avisa */ }
        }
    }

    /// <summary>Existe um snapshot guardado para este item?</summary>
    public static bool Has(string itemId)
    {
        lock (Gate) return LoadAll().ContainsKey(itemId);
    }

    /// <summary>Descarta o snapshot depois de uma restauração completa.</summary>
    private static void Remove(string itemId)
    {
        var all = LoadAll();
        if (all.Remove(itemId)) SaveAll(all);
    }

    // ------------------------------------------------------------------ restauração

    /// <summary>
    /// Restaura o estado original guardado para o item. Devolve null quando tudo voltou;
    /// uma mensagem quando algo ficou de fora (o snapshot é mantido para tentar de novo).
    /// Sem snapshot, devolve erro informando — nunca finge que restaurou.
    /// </summary>
    public static string? Restore(string itemId)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Restaurar o debloat do Windows");
        lock (Gate)
        {
            List<DebloatValueSnapshot> values;
            var all = LoadAll();
            if (!all.TryGetValue(itemId, out values!) || values.Count == 0)
                return "sem o estado original guardado (o ajuste foi feito antes desta versão)";

            var errors = new List<string>();
            foreach (var v in values)
            {
                string? error = RestoreValue(v);
                if (error != null) errors.Add($"{v.Name}: {error}");
            }
            if (errors.Count == 0)
            {
                Remove(itemId);
                return null;
            }
            return string.Join(" · ", errors.Take(3));
        }
    }

    private static string? RestoreValue(DebloatValueSnapshot v)
    {
        try
        {
            if (v.Kind == "Erro") return v.Data ?? "não foi possível ler o estado original";
            if (!v.Restorable) return $"o tipo original ({v.Kind}) não pode ser regravado";

            var hive = v.Hive == Registry.LocalMachine.Name ? Registry.LocalMachine : Registry.CurrentUser;

            if (!v.KeyExisted)
            {
                // A chave não existia: some com o valor criado e com a chave, se ela ficou vazia.
                using (var key = hive.OpenSubKey(v.Path, true))
                {
                    if (key == null) return null;
                    key.DeleteValue(v.Name, false);
                    if (key.ValueCount == 0 && key.SubKeyCount == 0)
                    {
                        int cut = v.Path.LastIndexOf('\\');
                        if (cut > 0)
                        {
                            using var parent = hive.OpenSubKey(v.Path[..cut], true);
                            parent?.DeleteSubKey(v.Path[(cut + 1)..], false);
                        }
                    }
                }
                return null;
            }

            if (!v.ValueExisted)
            {
                using var key = hive.OpenSubKey(v.Path, true);
                key?.DeleteValue(v.Name, false);
                return null;
            }

            using (var key = hive.OpenSubKey(v.Path, true))
            {
                if (key == null) return "a chave original não existe mais";
                switch (v.Kind)
                {
                    case "DWord":
                        key.SetValue(v.Name, int.Parse(v.Data!, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                        break;
                    case "QWord":
                        key.SetValue(v.Name, long.Parse(v.Data!, CultureInfo.InvariantCulture), RegistryValueKind.QWord);
                        break;
                    case "String":
                        key.SetValue(v.Name, v.Data ?? "", RegistryValueKind.String);
                        break;
                    case "ExpandString":
                        key.SetValue(v.Name, v.Data ?? "", RegistryValueKind.ExpandString);
                        break;
                    case "MultiString":
                        key.SetValue(v.Name, JsonSerializer.Deserialize<string[]>(v.Data ?? "[]") ?? Array.Empty<string>(), RegistryValueKind.MultiString);
                        break;
                    case "Binary":
                        key.SetValue(v.Name, Convert.FromBase64String(v.Data ?? ""), RegistryValueKind.Binary);
                        break;
                }
            }
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
