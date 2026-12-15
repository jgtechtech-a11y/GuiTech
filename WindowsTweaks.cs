using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GuiTech;

/// <summary>
/// Ajuste do Windows para jogos: lê o estado atual, aplica e guarda o valor original (em AppSettings.TweakBackup)
/// na primeira vez que é alterado, para "Restaurar originais" desfazer tudo.
/// Só ajustes documentados e reversíveis; nada que reduza a segurança (Defender, VBS/HVCI, UAC, Windows Update).
/// </summary>
public sealed class Tweak : INotifyPropertyChanged
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Effect { get; init; } = "";
    public bool NeedsRestart { get; init; }
    internal Func<bool?> Read { get; init; } = () => null;
    internal Action<bool, AppSettings> Write { get; init; } = (_, _) => { };
    internal Action<AppSettings> Restore { get; init; } = _ => { };

    private bool _isOn;
    public bool IsOn { get => _isOn; set { _isOn = value; Changed(nameof(IsOn)); } }
    private string _status = "";
    public string Status { get => _status; set { _status = value; Changed(nameof(Status)); } }
    public string Badge => NeedsRestart ? "REQUER REINICIAR" : "";

    public void Refresh() => IsOn = Read() ?? false;

    private void Changed(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    public event PropertyChangedEventHandler? PropertyChanged;
}

public static class WindowsTweaks
{
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    public static List<Tweak> All() => new()
    {
        new Tweak
        {
            Id = "power", Title = "Plano de energia: Alto desempenho",
            Description = "Mantém a CPU pronta para subir o clock na hora, sem economia agressiva de energia.",
            Effect = "Menos engasgos e 1% low melhor em alguns jogos. Em notebooks gasta mais bateria.",
            Read = () => ActiveScheme()?.Equals(HighPerformance, StringComparison.OrdinalIgnoreCase),
            Write = (on, s) =>
            {
                if (!s.TweakBackup.ContainsKey("power"))
                {
                    // Sem saber qual era o plano original não dá para desfazer: em vez de
                    // guardar null e depois cair no "Equilibrado", recusa a alteração.
                    string? current = ActiveScheme();
                    if (current == null)
                        throw new InvalidOperationException("não foi possível ler o plano de energia atual");
                    s.TweakBackup["power"] = current;
                }
                if (on)
                {
                    // Alguns PCs vêm sem o plano listado: duplicar o modelo padrão o recria com o mesmo GUID.
                    if (!PowerCfg("/list").Contains(HighPerformance, StringComparison.OrdinalIgnoreCase))
                        PowerCfg($"-duplicatescheme {HighPerformance} {HighPerformance}");
                    ActivatePowerPlan(HighPerformance);
                }
                else if (s.TweakBackup["power"] is string prev && !prev.Equals(HighPerformance, StringComparison.OrdinalIgnoreCase))
                    ActivatePowerPlan(prev);
            },
            Restore = s =>
            {
                // Só limpa o backup quando a volta ao plano original foi comprovada: se o
                // powercfg falhar, a exceção preserva o GUID guardado para nova tentativa.
                if (s.TweakBackup.GetValueOrDefault("power") is string prev &&
                    !prev.Equals(HighPerformance, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(ActiveScheme(), prev, StringComparison.OrdinalIgnoreCase))
                    ActivatePowerPlan(prev);
            },
        },
        RegTweak("gamemode", "Modo de Jogo",
            "Dá prioridade ao jogo e evita que o Windows Update instale ou reinicie durante a partida.",
            "Recomendado ligado (é o padrão do Windows 11).",
            Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", on: 1, off: 0, absentMeansOn: true),
        new Tweak
        {
            Id = "gamedvr", Title = "Desativar gravação em segundo plano (Game DVR)",
            Description = "Desliga a captura contínua do Xbox Game Bar, que grava os últimos minutos de jogo o tempo todo.",
            Effect = "Recupera alguns FPS e reduz uso de GPU/disco. Você perde o \"gravar o que aconteceu\" do Game Bar.",
            Read = () => (ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled") ?? 1) == 0 &&
                         (ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") ?? 1) == 0,
            Write = (on, s) =>
            {
                SetDword(s, "gamedvr.a", Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", on ? 0 : 1);
                SetDword(s, "gamedvr.b", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", on ? 0 : 1);
            },
            Restore = s =>
            {
                RestoreDword(s, "gamedvr.a", Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
                RestoreDword(s, "gamedvr.b", Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
            },
        },
        RegTweak("hags", "Agendamento de GPU acelerado por hardware",
            "A própria placa de vídeo gerencia sua fila de trabalho, em vez da CPU.",
            "Necessário para o Frame Generation do DLSS 3/4. Pode reduzir latência. Requer GPU e driver compatíveis.",
            Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", on: 2, off: 1,
            absentMeansOn: false, needsRestart: true),
        new Tweak
        {
            Id = "windowed", Title = "Otimizações para jogos em janela",
            Description = "Faz jogos DirectX 10/11 em janela ou \"sem bordas\" usarem o modelo de apresentação moderno (flip).",
            Effect = "Menor latência e suporte a VRR/G-Sync em janela. Recurso do Windows 11.",
            Read = () => DxSettings().GetValueOrDefault("SwapEffectUpgradeEnable") == "1",
            Write = (on, s) =>
            {
                GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Alterar otimizações DirectX");
                if (!s.TweakBackup.ContainsKey("windowed"))
                    s.TweakBackup["windowed"] = Registry.CurrentUser.OpenSubKey(DxPath)?.GetValue("DirectXUserGlobalSettings") as string ?? "<ausente>";
                var d = DxSettings();
                d["SwapEffectUpgradeEnable"] = on ? "1" : "0";
                using var k = Registry.CurrentUser.CreateSubKey(DxPath)
                              ?? throw new InvalidOperationException("sem acesso à chave do DirectX");
                k.SetValue("DirectXUserGlobalSettings", string.Concat(d.Select(kv => $"{kv.Key}={kv.Value};")));
            },
            Restore = s =>
            {
                GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Restaurar otimizações DirectX");
                if (s.TweakBackup.GetValueOrDefault("windowed") is not string prev) return;
                using var k = Registry.CurrentUser.CreateSubKey(DxPath)
                              ?? throw new InvalidOperationException("sem acesso à chave do DirectX");
                if (prev == "<ausente>") k.DeleteValue("DirectXUserGlobalSettings", false);
                else k.SetValue("DirectXUserGlobalSettings", prev);
            },
        },
        new Tweak
        {
            Id = "mouse", Title = "Desligar aceleração do mouse",
            Description = "Desmarca \"Aprimorar precisão do ponteiro\": o cursor anda sempre a mesma distância para o mesmo movimento.",
            Effect = "Não muda FPS, mas deixa a mira consistente em jogos de tiro.",
            Read = () => ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed") == "0",
            Write = (on, s) =>
            {
                foreach (var n in new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" })
                    if (!s.TweakBackup.ContainsKey($"mouse.{n}")) s.TweakBackup[$"mouse.{n}"] = ReadString(Registry.CurrentUser, @"Control Panel\Mouse", n);
                var v = on ? new[] { "0", "0", "0" } : new[] { "1", "6", "10" }; // padrão do Windows
                ApplyMouse(v);
            },
            Restore = s =>
            {
                if (!s.TweakBackup.ContainsKey("mouse.MouseSpeed")) return;
                ApplyMouse(new[] { "MouseSpeed", "MouseThreshold1", "MouseThreshold2" }
                    .Select(n => s.TweakBackup.GetValueOrDefault($"mouse.{n}") ?? "0").ToArray());
            },
        },
    };

    /// <summary>Plano de energia Alto desempenho (recria o plano se este PC não o tiver listado).</summary>
    public static void UseHighPerformance()
    {
        if (!PowerCfg("/list").Contains(HighPerformance, StringComparison.OrdinalIgnoreCase))
            PowerCfg($"-duplicatescheme {HighPerformance} {HighPerformance}");
        ActivatePowerPlan(HighPerformance);
    }

    /// <summary>Plano de energia Equilibrado (o padrão do Windows, melhor para trabalhar e para bateria).</summary>
    public static void UseBalanced() => ActivatePowerPlan("381b4222-f694-41f0-9685-ff5bb260df2e");

    /// <summary>Desfaz tudo que foi alterado pelo app (valores guardados antes da primeira alteração).</summary>
    public static void RestoreAll(IEnumerable<Tweak> tweaks, AppSettings s)
    {
        // Só descarta o backup do que voltou de fato ao original. Se uma restauração falhar
        // (por exemplo sem administrador para uma chave HKLM), os valores originais continuam
        // guardados e o usuário pode tentar de novo — antes eles eram perdidos para sempre.
        var failed = new List<string>();
        foreach (var t in tweaks)
        {
            try { t.Restore(s); }
            catch (Exception ex) { failed.Add($"{t.Title}: {ex.Message}"); }
        }
        if (failed.Count > 0)
            throw new InvalidOperationException(string.Join(" · ", failed));
        s.TweakBackup.Clear();
        s.Save();
    }

    // ------------------------------------------------------------------ registro

    private static Tweak RegTweak(string id, string title, string desc, string effect, RegistryKey hive, string path, string name,
                                  int on, int off, bool absentMeansOn, bool needsRestart = false) => new()
    {
        Id = id, Title = title, Description = desc, Effect = effect, NeedsRestart = needsRestart,
        Read = () => (ReadDword(hive, path, name) is int v) ? v == on : absentMeansOn,
        Write = (enable, s) => SetDword(s, id, hive, path, name, enable ? on : off),
        Restore = s => RestoreDword(s, id, hive, path, name),
    };

    private static int? ReadDword(RegistryKey hive, string path, string name)
    {
        using var k = hive.OpenSubKey(path);
        return k?.GetValue(name) is int v ? v : null;
    }

    private static string? ReadString(RegistryKey hive, string path, string name)
    {
        using var k = hive.OpenSubKey(path);
        return k?.GetValue(name)?.ToString();
    }

    private static void SetDword(AppSettings s, string backupKey, RegistryKey hive, string path, string name, int value)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Alterar ajustes do Windows");
        if (!s.TweakBackup.ContainsKey(backupKey))
            s.TweakBackup[backupKey] = ReadDword(hive, path, name)?.ToString() ?? "<ausente>";
        using var k = hive.CreateSubKey(path)
                      ?? throw new InvalidOperationException("sem acesso à chave do registro " + path);
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    private static void RestoreDword(AppSettings s, string backupKey, RegistryKey hive, string path, string name)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Restaurar ajustes do Windows");
        if (s.TweakBackup.GetValueOrDefault(backupKey) is not string prev) return;
        using var k = hive.CreateSubKey(path)
                      ?? throw new InvalidOperationException("sem acesso à chave do registro " + path);
        if (prev == "<ausente>") k.DeleteValue(name, false);
        else k.SetValue(name, int.Parse(prev), RegistryValueKind.DWord);
    }

    private const string DxPath = @"Software\Microsoft\DirectX\UserGpuPreferences";

    /// <summary>"Chave=Valor;Chave=Valor;" → dicionário (o valor pode ter outras opções do usuário, que preservamos).</summary>
    private static Dictionary<string, string> DxSettings()
    {
        var d = new Dictionary<string, string>();
        string raw = Registry.CurrentUser.OpenSubKey(DxPath)?.GetValue("DirectXUserGlobalSettings") as string ?? "";
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) d[kv[0].Trim()] = kv[1].Trim();
        }
        return d;
    }

    private static void ApplyMouse(string[] v)
    {
        GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Alterar configurações do mouse");
        using (var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse")
                        ?? throw new InvalidOperationException("sem acesso à chave do mouse"))
        {
            k.SetValue("MouseSpeed", v[0]);
            k.SetValue("MouseThreshold1", v[1]);
            k.SetValue("MouseThreshold2", v[2]);
        }
        // Aplica na hora, sem precisar sair da conta.
        var p = v.Select(int.Parse).ToArray();
        SystemParametersInfo(0x0004 /* SPI_SETMOUSE */, 0, p, 0x01 | 0x02);
    }

    // ------------------------------------------------------------------ plano de energia

    private static string? ActiveScheme()
    {
        var m = System.Text.RegularExpressions.Regex.Match(PowerCfg("/getactivescheme"), @"[0-9a-fA-F\-]{36}");
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    // Execução do powercfg isolada atrás de uma interface interna: os testes trocam por um fake
    // (sucesso/falha/timeout) sem mexer no plano de energia real da máquina.
    internal interface IPowerCfgRunner
    {
        (int ExitCode, string Output, bool TimedOut) Run(string args);
    }

    private sealed class SystemPowerCfgRunner : IPowerCfgRunner
    {
        public (int ExitCode, string Output, bool TimedOut) Run(string args)
        {
            var psi = new ProcessStartInfo("powercfg.exe", args)
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
            };
            using var p = Process.Start(psi)!;
            // Leitura assíncrona: ReadToEnd bloqueante antes do WaitForExit tornaria o timeout
            // inalcançável para um powercfg travado com o stdout aberto (janela congelaria).
            var outputTask = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                try { outputTask.Wait(1000); } catch { }
                return (-1, outputTask.IsCompletedSuccessfully ? outputTask.Result : "", true);
            }
            return (p.ExitCode, outputTask.GetAwaiter().GetResult(), false);
        }
    }

    internal static IPowerCfgRunner PowerCfgRunnerImpl = new SystemPowerCfgRunner();

    private static bool IsReadOnlyPowerCfg(string args) =>
        args.StartsWith("/list", StringComparison.OrdinalIgnoreCase) ||
        args.StartsWith("/getactivescheme", StringComparison.OrdinalIgnoreCase);

    /// <summary>Saída do powercfg. Leituras toleram falha (devolvem o que houver); comandos que
    /// alteram o plano lançam em qualquer falha — sucesso falso aqui apagaria o backup do plano
    /// original no "Restaurar originais".</summary>
    private static string PowerCfg(string args)
    {
        if (!IsReadOnlyPowerCfg(args))
            GuiTechTestIsolation.ThrowIfPersistentOperationBlocked("Alterar o plano de energia");
        var (exitCode, output, timedOut) = PowerCfgRunnerImpl.Run(args);
        if (!IsReadOnlyPowerCfg(args) && (timedOut || exitCode != 0))
            throw new InvalidOperationException(
                $"powercfg {args} falhou ({(timedOut ? "tempo esgotado" : "código " + exitCode)}): {output.Trim()}");
        return output;
    }

    /// <summary>Ativa um plano e comprova lendo de volta. Sem essa confirmação, uma falha seria
    /// tratada como restauração concluída e o GUID original seria descartado.</summary>
    private static void ActivatePowerPlan(string guid)
    {
        PowerCfg($"/setactive {guid}");
        string? active = ActiveScheme();
        if (!string.Equals(active, guid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"o plano de energia não foi ativado (esperado {guid}, ativo {(active ?? "<ilegível>")})");
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, int[] data, uint winIni);
}
