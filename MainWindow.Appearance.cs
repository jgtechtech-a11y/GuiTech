using System.IO;
using System.Windows;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GuiTech;

/// <summary>Regras da imagem de fundo (sem interface, para testar): intensidade vira opacidade do véu.</summary>
public static class AppearanceRules
{
    /// <summary>Véu mais fechado = imagem discreta. 0,55 é o mínimo (imagem bem aparente).</summary>
    public const double MinDim = 0.55;

    /// <summary>Véu mais aberto = quase sólido.</summary>
    public const double MaxDim = 0.95;

    /// <summary>No tema claro o véu é branco e precisa fechar um pouco mais para o texto escuro manter contraste.</summary>
    public const double LightExtraDim = 0.06;

    /// <summary>Intensidade 0..100 (100 = imagem forte) → opacidade do véu 0,95..0,55.</summary>
    public static double DimFromStrength(double strength)
    {
        double s = double.IsNaN(strength) ? 45 : Math.Clamp(strength, 0, 100);
        return MaxDim - (MaxDim - MinDim) * (s / 100.0);
    }

    /// <summary>Opacidade do véu no tema atual (o claro soma um pouco).</summary>
    public static double ScrimOpacity(double strength, bool light)
    {
        double dim = DimFromStrength(strength) + (light ? LightExtraDim : 0);
        return Math.Clamp(dim, MinDim, 0.97);
    }
}

/// <summary>Aparência da janela: imagem de fundo opcional, véu e superfícies translúcidas.</summary>
public partial class MainWindow
{
    private bool _bgReady;
    private readonly DispatcherTimer _bgSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private bool BackgroundOn => BgLayer.Visibility == Visibility.Visible;

    /// <summary>Pasta das imagens copiadas (mesma pasta do settings.json).</summary>
    private static string BackgroundFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GuiTech");

    private void InitAppearance()
    {
        _bgSaveTimer.Tick += (_, _) =>
        {
            _bgSaveTimer.Stop();
            try { _settings.Save(); } catch { }
        };

        BgStrength.Value = Math.Clamp(_settings.BackgroundStrength, 0, 100);
        BgStrengthText.Text = $"{(int)BgStrength.Value}%";
        BgBlurCheck.IsChecked = _settings.BackgroundBlur;
        _bgReady = true;
        ApplyBackground();
    }

    /// <summary>Aplica a imagem salva (se existir), o véu do tema e a translucidez dos painéis.</summary>
    private void ApplyBackground()
    {
        BitmapImage? image = null;
        if (!string.IsNullOrWhiteSpace(_settings.BackgroundImage) && File.Exists(_settings.BackgroundImage))
            image = LoadBackground(_settings.BackgroundImage!);

        bool has = image != null;
        BgImage.Source = image;
        BgPreviewImage.Source = image;
        BgLayer.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        BgPreviewEmpty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        BgStrength.IsEnabled = has;
        BtnBgRemove.IsEnabled = has;

        ApplyBackgroundBlur();
        UpdateScrim();

        // Superfícies semitransparentes só fazem sentido com imagem atrás; sem imagem, paleta sólida de sempre.
        ThemeManager.Apply(ThemeManager.IsLight, has);

        BgStatus.Text = has
            ? $"Usando {Path.GetFileName(_settings.BackgroundImage!)}. Ajuste a intensidade até o texto ficar confortável."
            : "Sem imagem: o fundo é o sólido do tema. Escolha uma foto ou arte para usar atrás dos painéis.";
    }

    /// <summary>Atualiza o véu (imagem/preview) sem recarregar a imagem.</summary>
    private void UpdateScrim()
    {
        double opacity = AppearanceRules.ScrimOpacity(BgStrength.Value, ThemeManager.IsLight);
        BgScrim.Opacity = opacity;
        BgPreviewScrim.Opacity = opacity;
        BgStrengthText.Text = $"{(int)BgStrength.Value}%";
    }

    private void ApplyBackgroundBlur()
    {
        bool blur = _settings.BackgroundBlur && BackgroundOn;
        BgImage.Effect = blur ? SoftBlur(18) : null;
        BgPreviewImage.Effect = blur ? SoftBlur(10) : null;
    }

    private static BlurEffect SoftBlur(double radius) => new()
    {
        Radius = radius,
        KernelType = KernelType.Gaussian,
        RenderingBias = RenderingBias.Performance,
    };

    private static BitmapImage? LoadBackground(string path)
    {
        try
        {
            int width;
            using (var stream = File.OpenRead(path))
                width = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelWidth;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            // 4K continua nítido sem segurar uma foto de 50 MP na memória.
            if (width > 2560) bitmap.DecodePixelWidth = 2560;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch { return null; }
    }

    /// <summary>Copia a imagem para %APPDATA%\GuiTech (não depende do arquivo original).</summary>
    private static string CopyBackground(string source)
    {
        Directory.CreateDirectory(BackgroundFolder);
        string ext = Path.GetExtension(source).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif")) ext = ".png";
        string dest = Path.Combine(BackgroundFolder, "background" + ext);
        string tmp = dest + ".tmp";

        File.Copy(source, tmp, true);
        File.Move(tmp, dest, true); // sobrescreve a mesma extensão
        foreach (var old in Directory.GetFiles(BackgroundFolder, "background.*"))
            if (!old.Equals(dest, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(old); } catch { }

        return dest;
    }

    private void BtnBgChoose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolher imagem de fundo",
            Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp;*.gif|Todos os arquivos|*.*",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(this) != true) return;

        if (LoadBackground(dlg.FileName) == null)
        {
            MessageBox.Show(this, "Esse arquivo não abriu como imagem. Use JPG, PNG, BMP ou GIF.",
                            "Imagem de fundo", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _settings.BackgroundImage = CopyBackground(dlg.FileName);
            _settings.Save();
            ApplyBackground();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível usar essa imagem: " + ex.Message,
                            "Imagem de fundo", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnBgRemove_Click(object sender, RoutedEventArgs e)
    {
        string? old = _settings.BackgroundImage;
        _settings.BackgroundImage = null;
        try { _settings.Save(); } catch { }
        if (!string.IsNullOrEmpty(old))
            try { File.Delete(old); } catch { }
        ApplyBackground();
    }

    private void BgStrength_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_bgReady) return;
        UpdateScrim();
        _settings.BackgroundStrength = Math.Round(e.NewValue);
        _bgSaveTimer.Stop();
        _bgSaveTimer.Start();
    }

    private void BgBlur_Changed(object sender, RoutedEventArgs e)
    {
        if (!_bgReady) return;
        _settings.BackgroundBlur = BgBlurCheck.IsChecked == true;
        try { _settings.Save(); } catch { }
        ApplyBackgroundBlur();
    }
}
