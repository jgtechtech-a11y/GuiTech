using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace GuiTech;

/// <summary>
/// Troca entre modo escuro e claro substituindo os pincéis da paleta (Theme.xaml). O XAML os referencia com DynamicResource,
/// então a troca vale na hora, sem recarregar janelas. Overlay e aviso de dispositivo ficam sempre escuros (aparecem sobre jogos).
/// </summary>
public static class ThemeManager
{
    public static bool IsLight { get; private set; }

    /// <summary>
    /// Muda a cada aplicação da paleta. Desenhos feitos por código (que guardam pincéis em
    /// campos) usam isso para saber que precisam ser refeitos quando o tema troca.
    /// </summary>
    public static int Version { get; private set; }

    // Neutros com leve tom de teal (em vez de roxo) + acento teal dessaturado (#4FB3A9).
    // No tema claro o acento escurece para manter contraste sobre branco.
    private static readonly (object Key, string Dark, string Light)[] Palette =
    {
        ("Bg", "#070B0A", "#FAFBFB"),
        ("Panel", "#0B100E", "#F1F5F4"),
        ("Card", "#0E1311", "#FFFFFF"),
        ("Hover", "#161B19", "#E7EEEC"),
        ("Active", "#1F2422", "#DCEBE8"),
        ("Line", "#1C211F", "#D7E3E0"),
        ("LineStrong", "#2D3331", "#93A8A4"),
        ("Fg", "#E0E5E3", "#101715"),
        ("Muted", "#A0A6A3", "#44544F"),
        ("Faint", "#7E8683", "#65756F"),
        ("Ink", "#070B0A", "#FFFFFF"),
        ("ThumbBrush", "#242A28", "#D7E3E0"),
        ("ThumbHover", "#545A58", "#A2B8B3"),
        ("ThumbDrag", "#6EC8BF", "#2E8B80"),
        ("Accent", "#4FB3A9", "#128577"),
        ("AccentHover", "#6EC8BF", "#0B5F57"),
        ("AccentSoft", "#16332F", "#DDF0ED"),
        ("AccentInk", "#06231E", "#FFFFFF"),
        ("Good", "#4AA16D", "#15803D"),
        ("Warn", "#CA9C48", "#B45309"),
        (SystemColors.ControlBrushKey, "#070B0A", "#FAFBFB"),
        (SystemColors.HighlightBrushKey, "#16332F", "#DDF0ED"),
        (SystemColors.InactiveSelectionHighlightBrushKey, "#16332F", "#DDF0ED"),
    };

    /// <summary>Opacidade das superfícies quando há imagem de fundo (deixa a imagem aparecer de leve).</summary>
    private static readonly Dictionary<string, double> TranslucentAlpha = new()
    {
        ["Panel"] = 0.62,
        ["Card"] = 0.74,
        ["Hover"] = 0.80,
        ["Active"] = 0.86,
    };

    public static void Apply(bool light, bool translucent = false)
    {
        IsLight = light;
        Version++;
        var res = Application.Current.Resources;
        foreach (var (key, dark, lightHex) in Palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(light ? lightHex : dark);
            if (translucent && key is string k && TranslucentAlpha.TryGetValue(k, out var alpha))
                color = Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            res[key] = brush; // o XAML usa DynamicResource: trocar o pincel atualiza todos os controles na hora
        }
    }
}
