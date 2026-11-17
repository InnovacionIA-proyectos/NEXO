using System.Text.RegularExpressions;
using Nexo.Application.CasosDeUso.Solicitudes;

namespace Nexo.Application.CasosDeUso.LecturaExcel;

/// <summary>
/// Parte el texto de una celda en varias partes por un separador que indica la persona o propone la IA. Solo parte cuando el resultado es exactamente el
/// número de partes pedido y ninguna queda vacía; si no, devuelve false y la celda no se toca (nunca se inventa un valor).
/// Separadores: símbolos (guion y sus variantes, <c>/</c>, <c>|</c>, <c>,</c>, flechas, <c>x</c> entre números…), palabras (<c>a</c>, <c>hacia</c>, <c>y</c>),
/// el salto de línea de la celda y el paréntesis («BOGOTÁ (CUNDINAMARCA)»).
/// </summary>
public sealed partial class clsSeparadorDeTexto
{
    public const int MaxLargoSeparador = 30;
    public const string TodasLasApariciones = "todas";
    public const string PrimeraAparicion = "primera";
    public const string UltimaAparicion = "ultima";

    private enum Tipo { Simbolo, Palabra, SaltoDeLinea, Parentesis }

    private static readonly string[] Guiones = ["-", "–", "—", "‐", "‑", "−"];
    private static readonly string[] Flechas = ["→", "->", "=>", ">", "⇒", "➔"];
    private static readonly string[] Equis = ["x", "X", "×"];
    private static readonly string[] NombresDeSaltoDeLinea = ["salto de linea", "saltos de linea", "enter", "alt+enter", "alt enter", "retorno", "nueva linea", "linea nueva"];
    private static readonly string[] NombresDeParentesis = ["(", ")", "()", "(...)", "( )", "parentesis", "entre parentesis", "los parentesis"];

    private readonly Tipo _tipo;
    private readonly Regex _conEspacios;
    private readonly Regex? _sinEspacios;

    private clsSeparadorDeTexto(Tipo tipo, Regex conEspacios, Regex? sinEspacios)
    {
        _tipo = tipo;
        _conEspacios = conEspacios;
        _sinEspacios = sinEspacios;
    }

    /// <summary>El separador que describe el texto, o null si está vacío, es demasiado largo o no se entiende.</summary>
    public static clsSeparadorDeTexto? Crear(string? separador)
    {
        if (string.IsNullOrEmpty(separador) || separador.Length > MaxLargoSeparador) return null;

        if (separador.Contains('\n') || separador.Contains('\r')) return separador.All(c => char.IsWhiteSpace(c)) ? Linea() : null;
        var t = separador.Trim();
        if (t.Length == 0) return null;

        var clave = Clave(t);
        if (clave is "\\n" or "\\r\\n" or "\\r" || NombresDeSaltoDeLinea.Contains(clave)) return Linea();
        if (NombresDeParentesis.Contains(clave)) return new clsSeparadorDeTexto(Tipo.Parentesis, ParentesisRegex(), null);

        // Una palabra («a», «hacia», «y»): solo cuenta rodeada de espacios y sin distinguir mayúsculas ni tildes. La «x» es la de las dimensiones.
        if (t.All(c => char.IsLetter(c) || c == ' ') && !Equis.Contains(t) && t.Any(char.IsLetter))
        {
            var palabra = Regex.Escape(string.Join(' ', Clave(t).Split(' ', StringSplitOptions.RemoveEmptyEntries)));
            return new clsSeparadorDeTexto(Tipo.Palabra, new Regex($@"(?<=\s){palabra}(?=\s)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), null);
        }

        if (Equis.Contains(t))
            return new clsSeparadorDeTexto(Tipo.Simbolo, new Regex(@"(?<=[\d\s.,)])[xX×](?=[\d(\s])", RegexOptions.CultureInvariant), null);

        var alternativas = Guiones.Contains(t) ? Guiones : Flechas.Contains(t) ? Flechas : [t];
        var simbolo = string.Join("|", alternativas.OrderByDescending(a => a.Length).Select(Regex.Escape));
        var conEspacios = new Regex($@"\s+(?:{simbolo})\s+", RegexOptions.CultureInvariant);
        // Con espacios alrededor en lo que escribió la persona («  -  ») solo cuenta el separador con espacios; sin ellos, se prefiere el que los tiene y, si no, el pegado.
        var estricto = separador.Length != t.Length;
        return new clsSeparadorDeTexto(Tipo.Simbolo, conEspacios, estricto ? null : new Regex($@"\s*(?:{simbolo})\s*", RegexOptions.CultureInvariant));
    }

    /// <summary>Aparición válida (<c>todas</c>, <c>primera</c>, <c>ultima</c>; sin valor es <c>todas</c>), sin distinguir mayúsculas ni tildes.</summary>
    public static bool EsAparicionValida(string? aparicion) =>
        string.IsNullOrWhiteSpace(aparicion) || Clave(aparicion) is TodasLasApariciones or PrimeraAparicion or UltimaAparicion;

    /// <summary>El separador exige exactamente dos partes (el paréntesis separa «lo de afuera» de «lo de adentro»).</summary>
    public bool SoloDosPartes => _tipo == Tipo.Parentesis;

    /// <summary>
    /// Las <paramref name="partes"/> del texto, ya sin espacios. Con <paramref name="aparicion"/> <c>primera</c> o <c>ultima</c> parte solo por esa aparición del
    /// separador (para una palabra como «y» que también puede estar dentro de un nombre). False si no sale exactamente ese número de partes con contenido.
    /// </summary>
    public bool TryPartir(string? texto, int partes, string? aparicion, out IReadOnlyList<string> resultado)
    {
        resultado = [];
        var s = texto?.Trim();
        if (string.IsNullOrEmpty(s) || partes < 2) return false;

        if (_tipo == Tipo.Parentesis)
        {
            var m = _conEspacios.Match(s);
            if (partes != 2 || !m.Success) return false;
            return Aceptar([m.Groups["fuera"].Value, m.Groups["dentro"].Value], partes, out resultado);
        }

        if (_tipo == Tipo.SaltoDeLinea)
            return Aceptar(SaltoDeLineaRegex().Split(s).Where(p => p.Trim().Length > 0), partes, out resultado);

        // Una palabra se busca sin tildes; se corta sobre el texto original salvo que quitar las tildes cambie su largo.
        var buscado = _tipo == Tipo.Palabra ? clsResolucionDeCatalogos.SinTildes(s) : s;
        var original = buscado.Length == s.Length ? s : buscado;

        var coincidencias = Buscar(buscado);
        if (coincidencias.Count == 0) return false;

        var cual = aparicion is null ? TodasLasApariciones : Clave(aparicion);
        if (cual == PrimeraAparicion) coincidencias = [coincidencias[0]];
        else if (cual == UltimaAparicion) coincidencias = [coincidencias[^1]];

        var cortes = new List<string>();
        var desde = 0;
        foreach (var c in coincidencias)
        {
            cortes.Add(original[desde..c.Index]);
            desde = c.Index + c.Length;
        }
        cortes.Add(original[desde..]);
        return Aceptar(cortes, partes, out resultado);
    }

    private IReadOnlyList<(int Index, int Length)> Buscar(string texto)
    {
        var con = _conEspacios.Matches(texto).Select(m => (m.Index, m.Length)).ToList();
        if (con.Count > 0 || _sinEspacios is null) return con;
        return _sinEspacios.Matches(texto).Where(m => m.Length > 0).Select(m => (m.Index, m.Length)).ToList();
    }

    private static bool Aceptar(IEnumerable<string> partes, int esperadas, out IReadOnlyList<string> resultado)
    {
        var lista = partes.Select(p => p.Trim()).ToList();
        resultado = lista;
        return lista.Count == esperadas && lista.All(p => p.Length > 0);
    }

    private static clsSeparadorDeTexto Linea() => new(Tipo.SaltoDeLinea, SaltoDeLineaRegex(), null);

    /// <summary>Minúsculas y sin tildes, con los espacios colapsados.</summary>
    private static string Clave(string s) =>
        string.Join(' ', clsResolucionDeCatalogos.SinTildes(s).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"\r\n|\n|\r")]
    private static partial Regex SaltoDeLineaRegex();

    [GeneratedRegex(@"^(?<fuera>[^()]*?)\s*\((?<dentro>[^()]*)\)\s*$")]
    private static partial Regex ParentesisRegex();
}
