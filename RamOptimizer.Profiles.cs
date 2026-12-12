namespace GuiTech;

/// <summary>Política de apresentação. As flags não autorizam nem executam alterações no Windows.</summary>
public sealed record RamProfilePolicy(
    RamProfileKind Kind,
    string Title,
    string Summary,
    string ReviewGuidance,
    bool BroadStartupReview,
    bool PrioritizeMeasuredConsumption,
    bool OfferBackgroundAppGuidance,
    bool DiagnosticsFirst)
{
    // Regra comum obrigatória: nenhum perfil pode pré-selecionar ou desativar programas sozinho.
    public bool AutomaticallySelectStartupItems => false;
    public bool AllowsAutomaticStartupChanges => false;
}

public static class RamProfiles
{
    public const ulong BytesPerGiB = 1024UL * 1024UL * 1024UL;
    public const ulong EssentialUpperLimitBytes = 6UL * BytesPerGiB;
    public const ulong BalancedUpperLimitBytes = 12UL * BytesPerGiB;

    private static readonly RamProfilePolicy Essential = new(
        RamProfileKind.Essential4,
        "4 GB — Essencial",
        "Revise mais amplamente o que inicia com o Windows, sem limpeza automática.",
        "Avalie individualmente os programas que você não precisa iniciar com o Windows.",
        BroadStartupReview: true,
        PrioritizeMeasuredConsumption: true,
        OfferBackgroundAppGuidance: true,
        DiagnosticsFirst: false);

    private static readonly RamProfilePolicy Balanced = new(
        RamProfileKind.Balanced8,
        "8 GB — Equilibrado",
        "Priorize revisões seletivas e preserve a multitarefa.",
        "Comece pelos itens com consumo identificável e decida cada alteração individualmente.",
        BroadStartupReview: false,
        PrioritizeMeasuredConsumption: true,
        OfferBackgroundAppGuidance: true,
        DiagnosticsFirst: false);

    private static readonly RamProfilePolicy Performance = new(
        RamProfileKind.Performance16,
        "16 GB — Desempenho",
        "Diagnóstico primeiro, preservando jogos, cache e aplicativos pesados.",
        "Nenhuma desativação é recomendada por padrão; intervenções dependem de seleção expressa.",
        BroadStartupReview: false,
        PrioritizeMeasuredConsumption: false,
        OfferBackgroundAppGuidance: false,
        DiagnosticsFirst: true);

    public static IReadOnlyList<RamProfilePolicy> All { get; } = new[] { Essential, Balanced, Performance };

    public static RamProfilePolicy GetPolicy(RamProfileKind profile) => profile switch
    {
        RamProfileKind.Essential4 => Essential,
        RamProfileKind.Balanced8 => Balanced,
        RamProfileKind.Performance16 => Performance,
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Perfil de RAM desconhecido."),
    };

    /// <summary>Recomenda por RAM instalada em bytes, sem usar o texto arredondado da interface.</summary>
    public static RamProfileKind Recommend(ulong installedBytes)
    {
        if (installedBytes == 0) throw new ArgumentOutOfRangeException(nameof(installedBytes), "RAM instalada indisponível.");
        if (installedBytes <= EssentialUpperLimitBytes) return RamProfileKind.Essential4;
        if (installedBytes <= BalancedUpperLimitBytes) return RamProfileKind.Balanced8;
        return RamProfileKind.Performance16;
    }

    public static bool TryRecommend(ulong? installedBytes, out RamProfileKind recommended)
    {
        if (installedBytes is > 0)
        {
            recommended = Recommend(installedBytes.Value);
            return true;
        }

        recommended = default;
        return false;
    }

    /// <summary>A recomendação automática nunca substitui uma escolha manual válida.</summary>
    public static RamProfileKind SelectManually(RamProfileKind selected, ulong? installedBytes = null)
    {
        _ = GetPolicy(selected); // valida o enum; installedBytes é propositalmente irrelevante
        return selected;
    }
}
