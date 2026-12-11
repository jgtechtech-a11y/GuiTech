namespace GuiTech;

/// <summary>
/// Versão real do executável, como o usuário deve ver. Mostra o 4º componente quando ele
/// existe (0.25.19.4) em vez de truncar em 0.25.19; versões de 3 partes continuam iguais.
/// </summary>
internal static class AppVersion
{
    public static string Display
    {
        get
        {
            var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
            if (version == null) return "?";
            return version.Revision > 0 ? version.ToString(4) : version.ToString(3);
        }
    }
}
