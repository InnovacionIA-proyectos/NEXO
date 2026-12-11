using System.Globalization;
using System.Text.RegularExpressions;
using Nexo.Application.CasosDeUso.Solicitudes;

namespace Nexo.Application.CasosDeUso.MapeoExcel;

/// <summary>Conversiones deterministas y puras de una celda al valor de NEXO; lo que no se entiende se rechaza con un motivo en vez de adivinarse.</summary>
public static class clsConversoresDeCelda
{
    /// <summary>Cómo se leen los separadores de un número.</summary>
    public enum ModoNumero
    {
        /// <summary>Punto decimal. La coma solo se acepta como separador de miles (<c>1,234.56</c>).</summary>
        Invariante,

        /// <summary>Coma decimal y punto de miles (<c>1.234,56</c>).</summary>
        ComaDecimal,

        /// <summary>Para toneladas (<c>4,5</c> o <c>4.5</c>): una sola coma o punto es el decimal; con los dos, el último es el decimal.</summary>
        Toneladas,

        /// <summary>Para kilos (<c>1.500</c>, <c>1,500</c>, <c>1.500,5</c>): un separador seguido de exactamente tres dígitos es de miles; si no, es el decimal.</summary>
        Kilos,
    }

    private static readonly Regex Miles = new(@"^-?\d{1,3}(,\d{3})+(\.\d+)?$", RegexOptions.Compiled);
    private static readonly Regex NumeroSimple = new(@"^-?\d+(\.\d+)?$", RegexOptions.Compiled);
    private static readonly Regex Moneda = new(@"^(\$|COP)\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Un número, o false si la celda no es un número. Acepta <c>$</c> o <c>COP</c> delante y espacios; ninguna otra letra.</summary>
    public static bool TryNumero(string? texto, ModoNumero modo, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;

        var s = Moneda.Replace(texto.Replace(' ', ' ').Trim(), string.Empty).Replace(" ", string.Empty);
        if (s.Length == 0) return false;

        switch (modo)
        {
            case ModoNumero.ComaDecimal:
                s = s.Replace(".", string.Empty).Replace(',', '.');
                break;
            case ModoNumero.Toneladas:
                s = NormalizarToneladas(s);
                break;
            case ModoNumero.Kilos:
                s = NormalizarKilos(s);
                break;
            default:
                if (Miles.IsMatch(s)) s = s.Replace(",", string.Empty);
                break;
        }

        return NumeroSimple.IsMatch(s) && decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor);
    }

    private static string NormalizarToneladas(string s)
    {
        var punto = s.LastIndexOf('.');
        var coma = s.LastIndexOf(',');
        if (punto >= 0 && coma >= 0)
            return punto > coma ? s.Replace(",", string.Empty) : s.Replace(".", string.Empty).Replace(',', '.');
        return s.Replace(',', '.');
    }

    private static readonly Regex MilesConPunto = new(@"^-?\d{1,3}(\.\d{3})+$", RegexOptions.Compiled);

    private static string NormalizarKilos(string s)
    {
        var punto = s.LastIndexOf('.');
        var coma = s.LastIndexOf(',');
        if (punto >= 0 && coma >= 0) return NormalizarToneladas(s);
        if (punto >= 0) return MilesConPunto.IsMatch(s) ? s.Replace(".", string.Empty) : s;
        return Miles.IsMatch(s) ? s.Replace(",", string.Empty) : s.Replace(',', '.');
    }

    private static readonly Regex PesoSimple = new(@"^(?<a>[\d.,]+)\s*(?<u>[a-z]+)?$", RegexOptions.Compiled);
    private static readonly Regex PesoEnRango = new(
        @"^(?:de\s+|entre\s+)?(?<a>[\d.,]+)\s*(?<ua>[a-z]+)?\s*(?:a|-|–|—|y|hasta)\s*(?<b>[\d.,]+)\s*(?<ub>[a-z]+)?$", RegexOptions.Compiled);

    private static readonly Dictionary<string, decimal> KilosPorUnidad = new()
    {
        ["kg"] = 1m, ["kgs"] = 1m, ["kilo"] = 1m, ["kilos"] = 1m, ["kilogramo"] = 1m, ["kilogramos"] = 1m,
        ["t"] = 1000m, ["tn"] = 1000m, ["tm"] = 1000m, ["ton"] = 1000m, ["tons"] = 1000m, ["tonelada"] = 1000m, ["toneladas"] = 1000m,
    };

    /// <summary>
    /// Un peso escrito con unidad («4.5 ton», «1.500 kg») o en rango («de 8 a 17 ton», «8 - 17»), en kilos; de un rango se toma el tope. Sin unidad
    /// vale la de la columna (<paramref name="modoSinUnidad"/> y <paramref name="kilosPorUnidadDeLaColumna"/>). False si no se entiende.
    /// </summary>
    public static bool TryPeso(string? texto, ModoNumero modoSinUnidad, decimal kilosPorUnidadDeLaColumna, out decimal kilos)
    {
        kilos = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;

        var s = clsResolucionDeCatalogos.SinTildes(texto.Replace('\u00A0', ' ').Trim()).ToLowerInvariant();
        string a, b = string.Empty, unidad = string.Empty;
        var simple = PesoSimple.Match(s);
        if (simple.Success)
        {
            a = simple.Groups["a"].Value;
            unidad = simple.Groups["u"].Value;
        }
        else
        {
            var rango = PesoEnRango.Match(s);
            if (!rango.Success) return false;
            a = rango.Groups["a"].Value;
            b = rango.Groups["b"].Value;
            unidad = rango.Groups["ub"].Success && rango.Groups["ub"].Length > 0 ? rango.Groups["ub"].Value : rango.Groups["ua"].Value;
        }

        var modo = modoSinUnidad;
        var multiplicador = kilosPorUnidadDeLaColumna;
        if (unidad.Length > 0)
        {
            if (!KilosPorUnidad.TryGetValue(unidad, out multiplicador)) return false;
            modo = multiplicador == 1m ? ModoNumero.Kilos : ModoNumero.Toneladas;
        }

        if (!TryNumero(a, modo, out var primero)) return false;
        if (b.Length == 0) { kilos = primero * multiplicador; return true; }
        if (!TryNumero(b, modo, out var segundo)) return false;
        kilos = Math.Max(primero, segundo) * multiplicador;
        return true;
    }

    private static readonly HashSet<string> Si = ["SI", "S", "X", "TRUE", "VERDADERO", "1", "YES", "Y"];
    private static readonly HashSet<string> No = ["NO", "N", "FALSE", "FALSO", "0"];

    /// <summary>Un sí o un no (<c>sí</c>, <c>x</c>, <c>1</c>, <c>true</c>… / <c>no</c>, <c>0</c>, <c>false</c>…). False si no es ninguno de los dos.</summary>
    public static bool TryBooleano(string? texto, out bool valor)
    {
        valor = false;
        var n = clsResolucionDeCatalogos.Normalizar(texto);
        if (Si.Contains(n)) { valor = true; return true; }
        return No.Contains(n);
    }

    private static readonly string[] FormatosDeFecha =
    [
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy/MM/dd",
        "d/M/yyyy", "dd/MM/yyyy", "d/M/yyyy H:mm", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm:ss", "dd/MM/yyyy HH:mm:ss",
        "d-M-yyyy", "dd-MM-yyyy", "d-M-yy", "d/M/yy",
    ];

    /// <summary>Fecha día-primero (<c>31/10/2026</c>) o ISO. Sin hora vale hasta el final del día en Colombia (23:59:59, UTC-5): una «fecha límite 31/10» incluye el 31.</summary>
    public static bool TryFecha(string? texto, out DateTimeOffset valor)
    {
        valor = default;
        var s = texto?.Trim();
        if (string.IsNullOrEmpty(s)) return false;
        if (!DateTime.TryParseExact(s, FormatosDeFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)) return false;

        var sinHora = fecha.TimeOfDay == TimeSpan.Zero;
        var local = sinHora ? fecha.Date.AddDays(1).AddSeconds(-1) : fecha;
        valor = new DateTimeOffset(local, TimeSpan.FromHours(-5));
        return true;
    }

    private static readonly string[] SeparadoresConEspacios = [" - ", " – ", " — ", " / ", " > ", " → ", " | "];

    /// <summary>Parte «ORIGEN - DESTINO» por un separador con espacios (<c> - </c>, <c> / </c>, <c> → </c>) o un único guion; false si es ambiguo o una parte queda vacía.</summary>
    public static bool TryDividirOrigenDestino(string? texto, out string origen, out string destino)
    {
        origen = destino = string.Empty;
        var s = texto?.Trim();
        if (string.IsNullOrEmpty(s)) return false;

        foreach (var separador in SeparadoresConEspacios)
        {
            var partes = s.Split(separador, StringSplitOptions.None);
            if (partes.Length == 1) continue;
            return Asignar(partes, out origen, out destino);
        }

        var simple = s.Split('-');
        return simple.Length == 2 && Asignar(simple, out origen, out destino);
    }

    private static bool Asignar(string[] partes, out string origen, out string destino)
    {
        origen = destino = string.Empty;
        if (partes.Length != 2) return false;
        origen = partes[0].Trim();
        destino = partes[1].Trim();
        return origen.Length > 0 && destino.Length > 0;
    }
}
