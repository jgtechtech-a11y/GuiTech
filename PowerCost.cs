using System.Globalization;

namespace GuiTech;

/// <summary>
/// Estimativa de quanto o PC gasta de luz. A conta é simples e transparente:
/// potência (W) × horas por dia × 30 ÷ 1000 × tarifa (R$/kWh). Só CPU e GPU entram na
/// potência, então o valor é uma referência — não uma conta exata da concessionária.
/// </summary>
public static class PowerCost
{
    public const double DefaultTariff = 0.95; // R$/kWh (média residencial brasileira)
    public const double DefaultHours = 4;     // horas de uso por dia

    public static double MonthlyKwh(double watts, double hoursPerDay, double days = 30)
    {
        if (watts <= 0 || hoursPerDay <= 0 || days <= 0) return 0;
        return watts * hoursPerDay * days / 1000.0;
    }

    public static double MonthlyReais(double watts, double hoursPerDay, double tariff, double days = 30)
    {
        if (tariff <= 0) return 0;
        return MonthlyKwh(watts, hoursPerDay, days) * tariff;
    }

    public static string FormatReais(double value) =>
        "R$ " + value.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR"));

    /// <summary>Aceita "4", "4,5", "4.5" e "1.234,56" — o usuário digita do jeito que quiser.</summary>
    public static double ParseDouble(string? text, double fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        string normalized = text.Trim().Replace(" ", "");
        if (normalized.Contains(',')) normalized = normalized.Replace(".", "").Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0
            ? value : fallback;
    }

    public static double ClampHours(double value) => Math.Clamp(value, 0.1, 24);
    public static double ClampTariff(double value) => Math.Clamp(value, 0.01, 100);
}
