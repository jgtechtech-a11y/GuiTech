namespace GuiTech;

/// <summary>
/// Regras da lista de perfis de overclock (achar, salvar por nome, nome livre e texto de
/// resumo). Ficam separadas da janela para poderem ser testadas sem abrir a interface.
/// </summary>
public static class OcProfileStore
{
    /// <summary>Posição do perfil com esse nome (sem diferenciar maiúsculas/espaços nas pontas), ou -1.</summary>
    public static int IndexOf(IReadOnlyList<OcProfile> list, string name)
    {
        string key = name.Trim();
        if (key.Length == 0) return -1;
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Name.Trim(), key, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>Perfil com esse nome, ou null quando o nome é vazio ou não existe.</summary>
    public static OcProfile? Find(IReadOnlyList<OcProfile> list, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        int at = IndexOf(list, name);
        return at < 0 ? null : list[at];
    }

    /// <summary>Salva: substitui o perfil de mesmo nome (mantendo a posição) ou acrescenta no fim.</summary>
    public static void Save(List<OcProfile> list, OcProfile profile)
    {
        int at = IndexOf(list, profile.Name);
        if (at >= 0) list[at] = profile;
        else list.Add(profile);
    }

    /// <summary>Nome livre a partir de uma base: "Perfil", "Perfil 2", "Perfil 3"…</summary>
    public static string UniqueName(IReadOnlyList<OcProfile> list, string wanted)
    {
        string baseName = wanted.Trim();
        if (baseName.Length == 0) baseName = "Perfil";
        if (IndexOf(list, baseName) < 0) return baseName;
        for (int n = 2; n < 10000; n++)
        {
            string candidate = $"{baseName} {n}";
            if (IndexOf(list, candidate) < 0) return candidate;
        }
        return baseName;
    }

    /// <summary>Resumo curto do perfil: "GPU 1820 MHz · VRAM 1828 MHz · energia +16 %".</summary>
    public static string Describe(OcProfile profile)
        => $"GPU {profile.Core} MHz · VRAM {profile.Mem} MHz · energia " +
           Od8Tuning.Describe(profile.Power, "%", signed: true);

    /// <summary>O perfil corresponde aos três valores informados (para não reaplicar à toa)?</summary>
    public static bool Matches(OcProfile profile, int core, int memory, int power)
        => profile.Core == core && profile.Mem == memory && profile.Power == power;

    // ------------------------------------------------------------------ validação

    /// <summary>Por que um perfil não pode ser aplicado: campo ausente, valor inválido ou nada (válido).</summary>
    public enum OcProfileIssue { None, MissingField, InvalidValue }

    public readonly record struct OcProfileValidation(OcProfileIssue Issue, string Reason)
    {
        public bool Valid => Issue == OcProfileIssue.None;
    }

    /// <summary>
    /// Valida o que veio do settings.json ANTES de qualquer clamp. Campos que o JSON não trouxe
    /// chegam como 0: clock 0 MHz não existe, então é tratado como campo ausente — nunca como valor
    /// utilizável. Um perfil inválido não é "consertado" pelo clamp: ele é recusado.
    /// </summary>
    public static OcProfileValidation Validate(OcProfile? profile)
    {
        if (profile == null) return new(OcProfileIssue.MissingField, "o perfil não existe mais");
        if (string.IsNullOrWhiteSpace(profile.Name))
            return new(OcProfileIssue.MissingField, "o perfil não tem nome");
        if (profile.Core == 0) return new(OcProfileIssue.MissingField, "o clock da GPU não foi gravado no perfil");
        if (profile.Mem == 0) return new(OcProfileIssue.MissingField, "o clock da memória não foi gravado no perfil");
        if (profile.Core < 0 || profile.Mem < 0)
            return new(OcProfileIssue.InvalidValue, "clock negativo não é um valor aplicável");
        if (profile.Core > 100_000 || profile.Mem > 100_000)
            return new(OcProfileIssue.InvalidValue, $"clock fora de qualquer faixa plausível ({profile.Core}/{profile.Mem} MHz)");
        if (profile.Power is < -100 or > 100)
            return new(OcProfileIssue.InvalidValue, $"limite de energia {profile.Power}% fora da faixa plausível (-100% a +100%)");
        return new(OcProfileIssue.None, "");
    }

    /// <summary>
    /// Motivo pelo qual o perfil não cabe nos limites que ESTA placa informa agora, ou null quando cabe.
    /// Serve para a aplicação automática não transformar um perfil de outra realidade em outro perfil pelo clamp.
    /// </summary>
    public static string? OutOfRangeReason(OcProfile profile,
        int coreMin, int coreMax, int memMin, int memMax, int powerMin, int powerMax)
    {
        if (profile.Core < coreMin || profile.Core > coreMax)
            return $"clock da GPU {profile.Core} MHz fora da faixa desta placa ({coreMin}–{coreMax} MHz)";
        if (profile.Mem < memMin || profile.Mem > memMax)
            return $"clock da memória {profile.Mem} MHz fora da faixa desta placa ({memMin}–{memMax} MHz)";
        if (profile.Power < powerMin || profile.Power > powerMax)
            return $"limite de energia {profile.Power}% fora da faixa desta placa ({powerMin}% a {powerMax}%)";
        return null;
    }
}
