using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LibreHardwareMonitor.Hardware;

namespace GuiTech;

/// <summary>
/// Visão geral: painel de blocos com gráfico de área (CPU × GPU), desempenho, tabela de componentes, anéis de
/// memória/disco, eventos recentes e lista de verificação da saúde do PC.
/// </summary>
public partial class MainWindow
{
    public sealed record DashComponent(string Icon, string Name, string Model, string Temp, string Load, string Clock, string Power, string Target);
    public sealed record DashEvent(string Icon, string Title, string Detail, string Value, DateTime At)
    {
        public string When => At.Date == DateTime.Today ? $"hoje {At:HH:mm}" : $"{At:dd/MM HH:mm}";
    }
    public sealed record DashRingItem(Brush Swatch, string Label, string Value);
    public sealed record DashCheck(string Title, string Detail, bool Ok);

    private readonly record struct DashSample(float? CpuT, float? GpuT, float? CpuL, float? GpuL, float? CpuW, float? GpuW);

    private const int DashMax = 900; // 15 min a 1 amostra/s
    private readonly List<DashSample> _dash = new();

    // Elementos do gráfico criados uma vez e reaproveitados: recriar a árvore visual a cada
    // segundo gerava alocação e layout contínuos (cliques com atraso, GC constante).
    private bool _dashBuilt;
    private int _dashThemeVersion = -1;
    private readonly Line[] _dashGrid = new Line[3];
    private readonly TextBlock[] _dashGridLabel = new TextBlock[3];
    private readonly TextBlock[] _dashTimeLabel = new TextBlock[3];
    private Polyline? _dashGpu;
    private Polygon? _dashArea;
    private Polyline? _dashCpu;
    private Line? _dashMarker;
    private Ellipse? _dashDot;
    private Border? _dashBubble;
    private TextBlock? _dashBubbleText;
    private int _dashRingTick;
    private readonly List<DashEvent> _events = new();
    private List<DashCheck> _health = new();
    private DateTime _healthAt = DateTime.MinValue;
    private double _energyHours = PowerCost.DefaultHours;
    private double _energyTariff = PowerCost.DefaultTariff;

    // ---------------- coleta (a cada segundo, mesmo com a página fechada) ----------------

    private float? MainGpuLoad() => _gpus.Count == 0 ? null :
        _monitor.Rows.FirstOrDefault(r => r.Hardware == _gpus[0].Name && r.Type == SensorType.Load && r.Name == "GPU Core")?.RawValue;

    private float? CpuClockAvg()
    {
        var c = _monitor.Rows.Where(r => r.HardwareType == HardwareType.Cpu && r.Type == SensorType.Clock &&
                                         r.Name.StartsWith("Core #") && r.RawValue > 0).Select(r => r.RawValue!.Value).ToList();
        return c.Count > 0 ? c.Average() : null;
    }

    private void CollectDashSample()
    {
        _dash.Add(new DashSample(_monitor.CpuTemperature, MainGpuTemp(), _monitor.CpuLoad, MainGpuLoad(), _monitor.CpuPower, MainGpuPower()));
        if (_dash.Count > DashMax) _dash.RemoveAt(0);
        if (PageDash.IsVisible) UpdateDashboard(full: false);
    }

    // ---------------- eventos recentes ----------------

    private void AddEvent(string icon, string title, string detail, string value)
    {
        _events.Insert(0, new DashEvent(icon, title, detail, value, DateTime.Now));
        if (_events.Count > 30) _events.RemoveAt(_events.Count - 1);
        if (PageDash.IsVisible) ShowEvents();
    }

    /// <summary>Eventos já registrados antes desta sessão (resultados de benchmark e verificações salvos).</summary>
    private IEnumerable<DashEvent> SavedEvents()
    {
        foreach (var r in _settings.BenchRuns)
        {
            if (r.Multi is double m) yield return new DashEvent("", "Gui_Tech BENCH", "Render · multi-core", $"{m:N0} pts", r.Date);
            else if (r.Single is double s) yield return new DashEvent("", "Gui_Tech BENCH", "Render · single-core", $"{s:N0} pts", r.Date);
        }
        foreach (var r in _settings.BenchRecords)
        {
            var (icon, title) = r.Test switch
            {
                "gpu" => ("", "Cena de jogo (GPU)"),
                "sim" => ("", "Simulação de jogo"),
                "mem" => ("", "Memória e carregamento"),
                "oc" => ("", "Verificação de estabilidade"),
                "disk" => ("", "Benchmark de disco"),
                _ => ("", r.Test)
            };
            string first = r.Summary.Split('·')[0].Trim();
            string rest = r.Summary.Contains('·') ? r.Summary[(r.Summary.IndexOf('·') + 1)..].Trim() : "";
            yield return new DashEvent(icon, title, rest, first, r.Date);
        }
    }

    private void ShowEvents()
    {
        var list = _events.Concat(SavedEvents()).OrderByDescending(e => e.At).Take(4).ToList();
        DashEvents.ItemsSource = list;
        DashEventsEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- atualização ----------------

    private void DashOption_Checked(object sender, RoutedEventArgs e) { if (DashChart != null) DrawDashChart(); }
    private void DashChart_SizeChanged(object sender, SizeChangedEventArgs e) => DrawDashChart();
    private void DashBench_Click(object sender, RoutedEventArgs e) => NavBench.IsChecked = true;
    private void DashOptimize_Click(object sender, RoutedEventArgs e) => NavOptimize.IsChecked = true;

    private void DashGo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string page }) return;
        var nav = new RadioButton[] { NavSensors, NavGpu, NavSystem, NavDisks }.FirstOrDefault(n => (string)n.Tag == page);
        if (nav != null) nav.IsChecked = true;
    }

    // ---------------- custo de luz estimado ----------------

    private void InitEnergyCost()
    {
        _energyHours = PowerCost.ClampHours(_settings.EnergyHoursPerDay > 0
            ? _settings.EnergyHoursPerDay : PowerCost.DefaultHours);
        _energyTariff = PowerCost.ClampTariff(_settings.EnergyTariff > 0
            ? _settings.EnergyTariff : PowerCost.DefaultTariff);
        EnergyHours.Text = _energyHours.ToString("0.#");
        EnergyTariff.Text = _energyTariff.ToString("0.00");
        UpdateEnergyCost();
    }

    /// <summary>Horas/dia e tarifa são salvos ao sair do campo — sem botão de "aplicar".</summary>
    private void EnergyInput_LostFocus(object sender, RoutedEventArgs e)
    {
        _energyHours = PowerCost.ClampHours(PowerCost.ParseDouble(EnergyHours.Text, _energyHours));
        _energyTariff = PowerCost.ClampTariff(PowerCost.ParseDouble(EnergyTariff.Text, _energyTariff));
        EnergyHours.Text = _energyHours.ToString("0.#");
        EnergyTariff.Text = _energyTariff.ToString("0.00");
        _settings.EnergyHoursPerDay = _energyHours;
        _settings.EnergyTariff = _energyTariff;
        try { _settings.Save(); } catch { }
        UpdateEnergyCost();
    }

    private void UpdateEnergyCost()
    {
        if (DashEnergyNow == null || DashEnergyCost == null) return;
        double watts = (_monitor.CpuPower ?? 0) + (MainGpuPower() ?? 0);
        DashEnergyNow.Text = watts > 0 ? $"{watts:0} W agora (CPU+GPU)" : "sem leitura de consumo agora";
        DashEnergyCost.Text = watts > 0
            ? $"≈ {PowerCost.FormatReais(PowerCost.MonthlyReais(watts, _energyHours, _energyTariff))}/mês"
            : "≈ R$ —";
        DashEnergyCost.ToolTip = $"CPU + GPU · {_energyHours:0.#} h/dia · R$ {_energyTariff:0.00}/kWh. " +
                                 "O resto do PC (placa-mãe, discos, ventoinhas) não entra na conta.";
    }

    private void UpdateDashboard(bool full = true)
    {
        DrawDashChart();
        UpdateDashComponents();
        // Remontar os anéis (elipses + arcos + texto) a cada segundo não muda a leitura: um
        // redesenho a cada 3 amostras acompanha bem e evita layout/GC contínuos.
        if (full || ++_dashRingTick >= 3) { _dashRingTick = 0; UpdateDashRings(); }
        if (full)
        {
            UpdateDashScores();
            ShowEvents();
        }
        if (full || (DateTime.Now - _healthAt).TotalSeconds > 60) UpdateDashHealth();
    }

    private static string F(float? v, string fmt, string unit) => v is float x ? x.ToString(fmt) + unit : "—";

    private void UpdateDashComponents()
    {
        UpdateEnergyCost();
        var rows = new List<DashComponent>
        {
            new("", "Processador", GameCatalog.ShortCpuName(_cpuName),
                F(_monitor.CpuTemperature, "0", " °C"), F(_monitor.CpuLoad, "0", " %"), F(CpuClockAvg(), "0", " MHz"),
                F(_monitor.CpuPower, "0", " W"), "PageSensors"),
        };
        if (_gpus.Count > 0)
        {
            uint? clk = _gpus[0].NvmlHandle != IntPtr.Zero ? Nvml.Clock(_gpus[0].NvmlHandle, Nvml.ClockGraphics) : null;
            rows.Add(new("", "Placa de vídeo", GameCatalog.ShortGpuName(_gpus[0].Name),
                         F(MainGpuTemp(), "0", " °C"), F(MainGpuLoad(), "0", " %"), clk is uint c ? $"{c} MHz" : "—",
                         F(MainGpuPower(), "0", " W"), "PageGpu"));
        }
        var (total, avail) = Optimizer.MemoryStatus();
        if (total > 0)
        {
            double used = total - avail;
            rows.Add(new("", "Memória RAM", $"{total / 1073741824.0:0} GB instalados", "—", $"{used / total:P0}", "—",
                         $"{used / 1073741824.0:0.0} GB", "PageSystem"));
        }
        if (_drives.FirstOrDefault(d => d.Letter.StartsWith("C", StringComparison.OrdinalIgnoreCase)) is { } c0)
            rows.Add(new("", $"Disco {c0.Letter}", c0.Disk.Length > 0 ? c0.Disk : c0.Kind, "—", c0.UsedPercent, "—",
                         $"{DriveCard.Fmt(c0.Free)} livres", "PageDisks"));
        DashComponents.ItemsSource = rows;
    }

    private void UpdateDashScores()
    {
        var runs = _settings.BenchRuns.Where(r => r.Multi != null).ToList();
        if (runs.Count > 0)
        {
            DashScore.Text = $"{runs[0].Multi:N0}";
            DashScoreSub.Text = $"pts · render multi-core · {runs[0].Date:dd/MM HH:mm}";
            if (runs.Count > 1)
            {
                double d = runs[0].Multi!.Value - runs[1].Multi!.Value;
                DashScoreDelta.Text = d >= 0 ? $"▲ {d:N0}" : $"▼ {-d:N0}";
            }
            else DashScoreDelta.Text = "";
        }
        else { DashScore.Text = "—"; DashScoreDelta.Text = ""; DashScoreSub.Text = "rode o Gui_Tech BENCH para ter uma nota"; }

        string Last(string test) => _settings.BenchRecords.FirstOrDefault(r => r.Test == test)?.Summary.Split('·')[0].Trim() ?? "—";
        var single = _settings.BenchRuns.FirstOrDefault(r => r.Single != null)?.Single;
        DashScores.ItemsSource = new[]
        {
            new KeyValuePair<string, string>("Render single-core", single is double s ? $"{s:N0} pts" : "—"),
            new KeyValuePair<string, string>("Cena de jogo (GPU)", Last("gpu")),
            new KeyValuePair<string, string>("Simulação de jogo", Last("sim")),
        };
        DashCpuName.Text = GameCatalog.ShortCpuName(_cpuName);
        DashGpuName.Text = _gpus.Count > 0 ? GameCatalog.ShortGpuName(_gpus[0].Name) : "—";
    }

    // ---------------- gráfico de área ----------------

    private SolidColorBrush? _dashFg;
    private Brush? _dashFaint;
    private FontFamily? _dashMono;

    private void BuildDashChart()
    {
        DashChart.Children.Clear();
        _dashFg = (SolidColorBrush)FindResource("Fg");
        _dashFaint = (Brush)FindResource("Faint");
        _dashMono = (FontFamily)FindResource("Mono");

        for (int k = 0; k < 3; k++)
        {
            _dashGrid[k] = new Line { Stroke = (Brush)FindResource("Line"), StrokeDashArray = new DoubleCollection { 5, 5 } };
            _dashGridLabel[k] = new TextBlock { FontSize = 11, Foreground = _dashFaint, FontFamily = _dashMono };
            _dashTimeLabel[k] = new TextBlock { FontSize = 11, Foreground = _dashFaint };
            DashChart.Children.Add(_dashGrid[k]);
            DashChart.Children.Add(_dashGridLabel[k]);
        }
        for (int k = 0; k < 3; k++) DashChart.Children.Add(_dashTimeLabel[k]);

        _dashGpu = new Polyline
        {
            Stroke = (Brush)FindResource("Muted"), StrokeThickness = 1.5,
            StrokeDashArray = new DoubleCollection { 3, 2 }, StrokeLineJoin = PenLineJoin.Round
        };
        var col = _dashFg.Color;
        _dashArea = new Polygon
        {
            Fill = new LinearGradientBrush(Color.FromArgb(0x55, col.R, col.G, col.B), Color.FromArgb(0x00, col.R, col.G, col.B), 90)
        };
        _dashCpu = new Polyline { Stroke = _dashFg, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        _dashMarker = new Line { Stroke = _dashFaint, StrokeDashArray = new DoubleCollection { 3, 3 } };
        _dashDot = new Ellipse { Width = 11, Height = 11, Stroke = _dashFg, StrokeThickness = 2, Fill = (Brush)FindResource("Card") };
        _dashBubbleText = new TextBlock { FontFamily = _dashMono, FontWeight = FontWeights.SemiBold, Foreground = _dashFg };
        _dashBubble = new Border
        {
            Background = (Brush)FindResource("Hover"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5),
            Child = _dashBubbleText
        };

        DashChart.Children.Add(_dashGpu);
        DashChart.Children.Add(_dashArea);
        DashChart.Children.Add(_dashCpu);
        DashChart.Children.Add(_dashMarker);
        DashChart.Children.Add(_dashDot);
        DashChart.Children.Add(_dashBubble);
        _dashBuilt = true;
        _dashThemeVersion = ThemeManager.Version;
    }

    private void SetDashSeriesVisible(bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Collapsed;
        if (_dashGpu != null) _dashGpu.Visibility = v;
        if (_dashArea != null) _dashArea.Visibility = v;
        if (_dashCpu != null) _dashCpu.Visibility = v;
        if (_dashMarker != null) _dashMarker.Visibility = v;
        if (_dashDot != null) _dashDot.Visibility = v;
        if (_dashBubble != null) _dashBubble.Visibility = v;
    }

    private void DrawDashChart()
    {
        double w = DashChart.ActualWidth, h = DashChart.ActualHeight;
        if (w < 80 || h < 60) return;

        int range = int.Parse(CheckedTag(DashRangePanel) ?? "300");
        string metric = CheckedTag(DashMetricPanel) ?? "temp";
        Func<DashSample, float?> cpu = metric switch { "load" => s => s.CpuL, "power" => s => s.CpuW, _ => s => s.CpuT };
        Func<DashSample, float?> gpu = metric switch { "load" => s => s.GpuL, "power" => s => s.GpuW, _ => s => s.GpuT };
        string unit = metric switch { "load" => " %", "power" => " W", _ => " °C" };
        string name = metric switch { "load" => "CARGA", "power" => "CONSUMO", _ => "TEMPERATURA" };
        var data = _dash.Skip(Math.Max(0, _dash.Count - range)).ToList();

        // Cabeçalho: valor atual grande + variação no período (como o par e a cotação da referência).
        float? cNow = data.Count > 0 ? cpu(data[^1]) : null, gNow = data.Count > 0 ? gpu(data[^1]) : null;
        DashChartLabel.Text = $"CPU · {name}";
        DashChartValue.Text = cNow is float cv ? $"{cv:0.#}{unit}" : "—";
        DashChartValue2.Text = gNow is float gv ? $"{gv:0.#}{unit}" : "—";
        var firstC = data.Select(cpu).FirstOrDefault(v => v != null);
        DashChartDelta.Text = cNow is float a && firstC is float b
            ? $"{(a - b >= 0 ? "+" : "")}{a - b:0.#}{unit} em {(range >= 60 ? $"{range / 60} min" : $"{range} s")}"
            : cNow == null && metric != "load" ? "sem leitura da CPU (veja o aviso no menu)" : "coletando…";

        var all = data.SelectMany(s => new[] { cpu(s), gpu(s) }).Where(v => v != null).Select(v => (double)v!.Value).ToList();
        double yMin = metric == "temp" ? 20 : 0;
        double yMax = metric switch
        {
            "load" => 100,
            "power" => Math.Max(50, all.Count > 0 ? all.Max() * 1.2 : 50),
            _ => Math.Max(90, all.Count > 0 ? all.Max() + 5 : 90)
        };
        const double left = 48, bottom = 22, top = 8;
        double plotW = w - left, plotH = h - top - bottom;
        double X(int i) => left + plotW * i / Math.Max(1, range - 1) + plotW * (range - data.Count) / Math.Max(1, range - 1);
        double Y(double v) => top + plotH * (1 - (Math.Clamp(v, yMin, yMax) - yMin) / (yMax - yMin));

        // Tema trocado: os pincéis guardados são os antigos, então o gráfico é refeito.
        if (!_dashBuilt || _dashThemeVersion != ThemeManager.Version) BuildDashChart();
        var fg = _dashFg!;
        var faint = _dashFaint!;
        var mono = _dashMono!;

        // Grade tracejada horizontal + rótulos (como na referência)
        for (int k = 0; k <= 2; k++)
        {
            double v = yMin + (yMax - yMin) * k / 2, y = Y(v);
            var grid = _dashGrid[k];
            grid.X1 = left; grid.X2 = w; grid.Y1 = y; grid.Y2 = y;
            var lbl = _dashGridLabel[k];
            lbl.Text = $"{v:0}{unit.Trim()}";
            Canvas.SetLeft(lbl, 0); Canvas.SetTop(lbl, y - 8);
        }
        // Eixo de tempo
        string[] xs = { range >= 60 ? $"-{range / 60} min" : $"-{range} s", range >= 120 ? $"-{range / 120} min" : $"-{range / 2} s", "agora" };
        for (int k = 0; k < 3; k++)
        {
            var t = _dashTimeLabel[k];
            t.Text = xs[k];
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(t, Math.Clamp(left + plotW * k / 2 - t.DesiredSize.Width / 2, left, w - t.DesiredSize.Width));
            Canvas.SetTop(t, h - 16);
        }

        var gLine = _dashGpu!;
        gLine.Points.Clear();
        for (int i = 0; i < data.Count; i++) if (gpu(data[i]) is float g) gLine.Points.Add(new Point(X(i), Y(g)));

        // CPU: área com degradê monocromático + linha
        var pts = new List<Point>();
        for (int i = 0; i < data.Count; i++) if (cpu(data[i]) is float c) pts.Add(new Point(X(i), Y(c)));
        if (data.Count < 2 || pts.Count < 2)
        {
            SetDashSeriesVisible(false);
            return;
        }
        SetDashSeriesVisible(true);

        var area = _dashArea!;
        area.Points.Clear();
        foreach (var p in pts) area.Points.Add(p);
        area.Points.Add(new Point(pts[^1].X, top + plotH));
        area.Points.Add(new Point(pts[0].X, top + plotH));

        var line = _dashCpu!;
        line.Points.Clear();
        foreach (var p in pts) line.Points.Add(p);

        // Marcador do valor atual com balão (como o "76,000 B" da referência)
        var last = pts[^1];
        var marker = _dashMarker!;
        marker.X1 = last.X; marker.X2 = last.X; marker.Y1 = top; marker.Y2 = top + plotH;

        var dot = _dashDot!;
        Canvas.SetLeft(dot, last.X - 5.5); Canvas.SetTop(dot, last.Y - 5.5);

        var bubble = _dashBubble!;
        _dashBubbleText!.Text = DashChartValue.Text;
        bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(bubble, Math.Max(left, last.X - bubble.DesiredSize.Width - 10));
        Canvas.SetTop(bubble, Math.Clamp(last.Y - bubble.DesiredSize.Height - 10, 0, h - bubble.DesiredSize.Height));
    }

    // ---------------- anéis concêntricos ----------------

    private void UpdateDashRings()
    {
        var (total, avail) = Optimizer.MemoryStatus();
        double ram = total > 0 ? (double)(total - avail) / total : 0;
        double? vram = null;
        if (_gpus.Count > 0 && _gpus[0].NvmlHandle != IntPtr.Zero && Nvml.MemoryInfo(_gpus[0].NvmlHandle) is Nvml.Memory m && m.Total > 0)
            vram = (double)m.Used / m.Total;
        var c0 = _drives.FirstOrDefault(d => d.Letter.StartsWith("C", StringComparison.OrdinalIgnoreCase));

        DashMemHero.Text = total > 0 ? $"{(total - avail) / 1073741824.0:0.0} GB" : "—";
        DashMemSub.Text = total > 0 ? $"de RAM em uso · {total / 1073741824.0:0} GB instalados" : "";

        Brush fg = (Brush)FindResource("Fg"), muted = (Brush)FindResource("Muted"), faint = (Brush)FindResource("Faint");
        var rings = new List<(double Frac, Brush Brush, string Label)> { (ram, fg, "RAM") };
        if (vram is double v) rings.Add((v, muted, "VRAM"));
        if (c0 != null) rings.Add((c0.UsedFraction, faint, $"Disco {c0.Letter}"));

        DashRings.Children.Clear();
        double cx = DashRings.Width / 2, cy = DashRings.Height / 2;
        for (int i = 0; i < rings.Count; i++)
        {
            double r = 86 - i * 22;
            DashRings.Children.Add(new Ellipse
            {
                Width = r * 2, Height = r * 2, Stroke = (Brush)FindResource("Line"), StrokeThickness = 12,
                Margin = new Thickness(cx - r, cy - r, 0, 0)
            });
            var arc = new Path { Data = RingArc(rings[i].Frac, cx, cy, r), Stroke = rings[i].Brush, StrokeThickness = 12,
                                 StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            DashRings.Children.Add(arc);
        }
        var center = new TextBlock { Text = $"{ram:P0}", FontFamily = (FontFamily)FindResource("Mono"), FontSize = 16, FontWeight = FontWeights.SemiBold,
                                     Foreground = fg };
        center.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(center, cx - center.DesiredSize.Width / 2); Canvas.SetTop(center, cy - center.DesiredSize.Height / 2);
        DashRings.Children.Add(center);

        DashRingLegend.ItemsSource = rings.Select(r => new DashRingItem(r.Brush, r.Label, $"{r.Frac:P0}")).ToList();
    }

    private static Geometry RingArc(double frac, double cx, double cy, double r)
    {
        frac = Math.Clamp(frac, 0, 0.9999);
        if (frac <= 0.001) return Geometry.Empty;
        double a = frac * 2 * Math.PI;
        var fig = new PathFigure { StartPoint = new Point(cx, cy - r) };
        fig.Segments.Add(new ArcSegment(new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a)), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true));
        var g = new PathGeometry(new[] { fig });
        g.Freeze();
        return g;
    }

    // ---------------- saúde do PC ----------------

    private void UpdateDashHealth()
    {
        _healthAt = DateTime.Now;

        var history = _settings.PcScoreHistory;
        if (history.Count > 0)
        {
            var last = history[^1];
            DashPcScore.Text = last.Score.ToString();
            DashPcScoreSub.Text = $"/100 · {PcScore.VerdictFor(last.Score)} · {last.Date:dd/MM HH:mm}";
        }
        else
        {
            DashPcScore.Text = "—";
            DashPcScoreSub.Text = "rode Verificar PC";
        }

        DashCheck Item(bool ok, string title, string okText, string badText) => new(title, ok ? okText : badText, ok);

        var list = new List<DashCheck>();
        if (_monitor.IsOpen) // enquanto detecta o hardware, ainda não dá para saber
        {
            var sensors = _monitor.DiagnoseCpuSensors();
            list.Add(Item(sensors == SensorMonitor.CpuSensorProblem.None, "Sensores da CPU",
                          "Temperatura e consumo disponíveis.", SensorMonitor.Explain(sensors).Split('.')[0] + "."));
        }

        var errs = OcCheck.ErrorsSince(DateTime.Now.AddDays(-7));
        list.Add(Item(errs.Error == null && errs.Total == 0, "Sem erros de hardware",
                      "Nenhum WHEA ou reinício do driver de vídeo em 7 dias.",
                      errs.Error != null ? "Não foi possível ler o registro do Windows."
                                         : $"{errs.Whea} WHEA · {errs.GpuResets} reinícios do driver em 7 dias."));

        var gm = _tweaks.FirstOrDefault(t => t.Id == "gamemode");
        var dvr = _tweaks.FirstOrDefault(t => t.Id == "gamedvr");
        try { gm?.Refresh(); dvr?.Refresh(); } catch { }
        if (gm != null) list.Add(Item(gm.IsOn, "Modo de Jogo ligado", "O Windows prioriza o jogo.", "Desligado: ligue em Gui_Tech OTIMIZA."));
        if (dvr != null) list.Add(Item(dvr.IsOn, "Gravação em segundo plano desligada", "O Game Bar não grava o tempo todo.",
                                       "O Game DVR está gravando: custa FPS."));

        try
        {
            var (reserved, inUse) = UsbCleaner.ComStatus();
            int stuck = reserved.Except(inUse).Count();
            list.Add(Item(stuck == 0, "Portas COM livres", "Nenhum número COM preso.",
                          $"{stuck} números presos por dispositivos antigos."));
        }
        catch { }

        _health = list;
        DashHealth.ItemsSource = _health;
    }
}
