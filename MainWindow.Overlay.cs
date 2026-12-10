using System.Windows;
using System.Windows.Controls;
using LibreHardwareMonitor.Hardware;

namespace GuiTech;

/// <summary>Overlay: o que mostrar (escolhido na aba Overlay) e a montagem das linhas de sensores.</summary>
public partial class MainWindow
{
    private HashSet<string>? _ovShow;
    private HashSet<string> OvShow => _ovShow ??= _settings.OverlayItems is { } l ? l.ToHashSet() : OverlayMetrics.Defaults();

    /// <summary>Cria as caixas de seleção da aba Overlay, agrupadas por componente.</summary>
    private void BuildOverlayPicker()
    {
        OvItemsPanel.Children.Clear();
        foreach (var group in OverlayMetrics.All.GroupBy(m => m.Group))
        {
            OvItemsPanel.Children.Add(new TextBlock
            {
                Text = group.Key.ToUpperInvariant(), Style = (Style)FindResource("Label"), Margin = new Thickness(0, 10, 0, 4),
            });
            var wrap = new WrapPanel();
            foreach (var m in group)
            {
                var cb = new CheckBox { Content = m.Label, Tag = m.Key, IsChecked = OvShow.Contains(m.Key), Margin = new Thickness(0, 0, 18, 6) };
                cb.Click += (_, _) =>
                {
                    if (cb.IsChecked == true) OvShow.Add(m.Key); else OvShow.Remove(m.Key);
                    SaveOverlayItems();
                };
                wrap.Children.Add(cb);
            }
            OvItemsPanel.Children.Add(wrap);
        }
    }

    private void SaveOverlayItems()
    {
        _settings.OverlayItems = OverlayMetrics.All.Select(m => m.Key).Where(OvShow.Contains).ToList();
        _settings.Save();
        UpdateOverlay();
    }

    private void OvPreset_Click(object sender, RoutedEventArgs e)
    {
        var keys = (string)((FrameworkElement)sender).Tag switch
        {
            "all" => OverlayMetrics.All.Select(m => m.Key).ToHashSet(),
            "min" => new HashSet<string> { "fps", "frametime", "low1" },
            _ => OverlayMetrics.Defaults(),
        };
        _ovShow = keys;
        SaveOverlayItems();
        BuildOverlayPicker();
    }

    // ------------------------------------------------------------------ leitura dos sensores

    /// <summary>Encontra o nome do hardware de GPU principal (AMD ou NVIDIA) detectado pelo LibreHardwareMonitor.</summary>
    private string? GpuHardwareName()
    {
        return _monitor.Rows.Where(r => r.HardwareType == HardwareType.GpuNvidia || r.HardwareType == HardwareType.GpuAmd)
                            .Select(r => r.Hardware)
                            .FirstOrDefault();
    }

    /// <summary>Busca um sensor de GPU sem exigir nome exato da placa ou do sensor.</summary>
    private float? GpuRow(SensorType type, params string[] names)
    {
        if (_monitor.Rows.Count == 0) return null;
        var hwName = GpuHardwareName();
        if (hwName == null) return null;
        // Primeiro tenta nome exato (rápido), depois variações.
        foreach (var name in names)
        {
            var v = _monitor.Rows.FirstOrDefault(r => r.Hardware == hwName && r.Type == type &&
                                                      r.Name == name && r.RawValue != null)?.RawValue;
            if (v != null) return v;
        }
        // Depois tenta startsWith (mais abrangente).
        foreach (var name in names)
        {
            var v = _monitor.Rows.FirstOrDefault(r => r.Hardware == hwName && r.Type == type &&
                                                      r.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                                                      r.RawValue != null)?.RawValue;
            if (v != null) return v;
        }
        return null;
    }

    private float? GpuRowStartsWith(SensorType type, params string[] names)
    {
        if (_monitor.Rows.Count == 0) return null;
        var hwName = GpuHardwareName();
        if (hwName == null) return null;
        foreach (var name in names)
        {
            var v = _monitor.Rows.FirstOrDefault(r => r.Hardware == hwName && r.Type == type &&
                                                      r.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                                                      r.RawValue != null)?.RawValue;
            if (v != null) return v;
        }
        return null;
    }

    private uint? MainGpuClock(int nvmlType, params string[] lhmNames)
    {
        if (_gpus.Count > 0 && _gpus[0].NvmlHandle != IntPtr.Zero && Nvml.Clock(_gpus[0].NvmlHandle, nvmlType) is uint c) return c;
        return GpuRow(SensorType.Clock, lhmNames) is float v && v > 0 ? (uint)v : null;
    }

    /// <summary>VRAM usada e total em GB: NVML quando disponível, senão LibreHardwareMonitor (MB).</summary>
    private (double Used, double Total)? MainGpuVram()
    {
        if (_gpus.Count == 0) return null;
        if (_gpus[0].NvmlHandle != IntPtr.Zero && Nvml.MemoryInfo(_gpus[0].NvmlHandle) is Nvml.Memory m && m.Total > 0)
            return (m.Used / 1073741824.0, m.Total / 1073741824.0);
        if (GpuRow(SensorType.SmallData, "GPU Memory Used", "Memory Used") is float u && GpuRow(SensorType.SmallData, "GPU Memory Total", "Memory Total") is float t && t > 0)
            return (u / 1024.0, t / 1024.0);
        return null;
    }

    private (float? Avg, float? Max) CpuClocks()
    {
        var cores = _monitor.Rows.Where(r => r.HardwareType == HardwareType.Cpu && r.Type == SensorType.Clock &&
                                             r.Name.StartsWith("Core #") && !r.Name.Contains("Effective") && r.RawValue > 0)
                                 .Select(r => r.RawValue!.Value).ToList();
        return cores.Count > 0 ? (cores.Average(), cores.Max()) : (null, null);
    }

    /// <summary>Monta as linhas GPU / VRAM / CPU / RAM só com o que foi escolhido; linha vazia não aparece.</summary>
    private List<OverlayLine> BuildOverlayLines(FrameStats? f)
    {
        var show = OvShow;
        var s = BottleneckAnalyzer.Sample(_monitor, _gpus.FirstOrDefault(), f);
        var lines = new List<OverlayLine>();
        string T(float? v) => v is float x ? $"{x:0} °C" : "—";
        string P(double? v) => v is double x ? $"{x:0}%" : "—";
        void Line(string label, List<string> parts) { if (parts.Count > 0) lines.Add(new OverlayLine(label, string.Join("  ", parts))); }

        var gpu = new List<string>();
        if (show.Contains("gpu_load")) gpu.Add(P(s.GpuLoad));
        if (show.Contains("gpu_temp")) gpu.Add(T(s.GpuTemp));
        if (show.Contains("gpu_hotspot")) gpu.Add("HS " + T(GpuRow(SensorType.Temperature, "GPU Hot Spot", "Hot Spot")));
        if (show.Contains("gpu_clock")) gpu.Add(MainGpuClock(Nvml.ClockGraphics, "GPU Core", "Core Clock", "GPU Clock") is uint c ? $"{c} MHz" : "— MHz");
        if (show.Contains("gpu_memclock")) gpu.Add(MainGpuClock(Nvml.ClockMem, "GPU Memory", "Memory Clock", "VRAM Clock") is uint mc ? $"mem {mc} MHz" : "mem —");
        if (show.Contains("gpu_power")) gpu.Add(MainGpuPower() is float w ? $"{w:0} W" : "— W");
        if (show.Contains("gpu_volt")) gpu.Add(GpuRow(SensorType.Voltage, "GPU Core", "Core Voltage", "Voltage") is float v ? $"{v:0.000} V" : "— V");
        if (show.Contains("gpu_fan"))
            gpu.Add(GpuRowStartsWith(SensorType.Fan, "GPU Fan", "Fan") is float rpm && rpm > 0 ? $"{rpm:0} RPM"
                  : GpuRowStartsWith(SensorType.Control, "GPU Fan", "Fan Control") is float pct ? $"fan {pct:0}%" : "fan —");
        if (show.Contains("gpu_perfcap"))
        {
            // NVIDIA informa o motivo oficial (PerfCap). Nas outras placas mostramos o limitador
            // calculado pelos sensores — a mesma regra do painel de gargalo.
            string cap = MainGpuPerfCap();
            if (cap.Length > 0) gpu.Add(cap);
            else if (s.GpuLoad != null || s.CpuTotal != null)
                gpu.Add("limite: " + BottleneckAnalyzer.Short(s.Classify()));
        }
        Line("GPU", gpu);

        var vram = new List<string>();
        var vr = MainGpuVram();
        if (show.Contains("vram_used")) vram.Add(vr is { } a ? $"{a.Used:0.0} GB" : "—");
        if (show.Contains("vram_pct")) vram.Add(P(s.VramPct));
        if (show.Contains("vram_temp")) vram.Add(T(GpuRow(SensorType.Temperature, "GPU Memory", "Memory")));
        Line("VRAM", vram);

        var cpu = new List<string>();
        var (avg, max) = CpuClocks();
        if (show.Contains("cpu_load")) cpu.Add(P(s.CpuTotal));
        if (show.Contains("cpu_maxcore")) cpu.Add(s.CpuMaxCore is float mx ? $"núcleo {mx:0}%" : "núcleo —");
        if (show.Contains("cpu_temp")) cpu.Add(T(s.CpuTemp));
        if (show.Contains("cpu_clock")) cpu.Add(avg is float ca ? $"{ca / 1000:0.00} GHz" : "— GHz");
        if (show.Contains("cpu_clockmax")) cpu.Add(max is float cm ? $"pico {cm / 1000:0.00} GHz" : "pico —");
        if (show.Contains("cpu_power")) cpu.Add(_monitor.CpuPower is float cw && cw > 0 ? $"{cw:0} W" : "— W"); // 0 = sem leitura (precisa de administrador)
        Line("CPU", cpu);

        var ram = new List<string>();
        var (total, availB) = Optimizer.MemoryStatus();
        if (show.Contains("ram_used")) ram.Add(total > 0 ? $"{(total - availB) / 1073741824.0:0.0} GB" : "—");
        if (show.Contains("ram_pct")) ram.Add(P(s.RamPct));
        Line("RAM", ram);
        return lines;
    }
}
