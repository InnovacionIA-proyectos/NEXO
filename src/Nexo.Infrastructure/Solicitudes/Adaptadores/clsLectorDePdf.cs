using Nexo.Application.CasosDeUso.LecturaExcel;
using Nexo.Application.Common.Exceptions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Nexo.Infrastructure.Solicitudes.Adaptadores;

/// <summary>
/// Lee un PDF con texto (no escaneado) y lo deja como una hoja de celdas, como si fuera un Excel: cada línea del PDF es una fila y las columnas salen de los
/// espacios en blanco que se repiten en las líneas con varias celdas. Todo es local y determinista: los valores son los caracteres del PDF, nunca los reescribe un modelo.
/// </summary>
public static class clsLectorDePdf
{
    public const string NombreDeLaHoja = "PDF";
    public const int MaxPaginas = 150;
    public const int MaxLineas = 10_000;
    public const int MaxColumnas = 30;
    public const int MinPalabras = 15;

    private const double SeparacionDeCeldas = 0.8;   // veces la altura de letra: más que un espacio entre palabras
    private const double ToleranciaDeLinea = 0.5;    // veces la altura de letra
    private const int HuecoMinimoEntreColumnas = 3;  // puntos
    private const double ProporcionMinimaDeColumna = 0.05;

    private sealed record Celda(double Izquierda, double Derecha, string Texto);

    private sealed class Linea(int pagina, int posicion, List<Celda> celdas)
    {
        public int Pagina { get; } = pagina;
        public int Posicion { get; } = posicion;
        public List<Celda> Celdas { get; } = celdas;
        public string Texto => string.Join(" ", Celdas.Select(c => c.Texto));
    }

    public static bool EsPdf(ReadOnlySpan<byte> inicio) =>
        inicio.Length >= 5 && inicio[0] == (byte)'%' && inicio[1] == (byte)'P' && inicio[2] == (byte)'D' && inicio[3] == (byte)'F' && inicio[4] == (byte)'-';

    /// <exception cref="clsValidationFailedException"><c>PDF_INVALIDO</c>, <c>PDF_DEMASIADAS_PAGINAS</c> o <c>PDF_SIN_TEXTO</c> (escaneado: solo tiene imagen).</exception>
    public static IReadOnlyList<clsHojaCruda> Leer(Stream pdf)
    {
        PdfDocument documento;
        try
        {
            documento = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        }
        catch (Exception ex)
        {
            throw new clsValidationFailedException("PDF_INVALIDO", $"No se pudo leer el PDF (¿está protegido con contraseña o dañado?): {ex.Message}");
        }

        using (documento)
        {
            if (documento.NumberOfPages > MaxPaginas)
                throw new clsValidationFailedException("PDF_DEMASIADAS_PAGINAS", $"El PDF tiene {documento.NumberOfPages} páginas; el máximo es {MaxPaginas}. Divídelo y súbelo por partes.");

            var lineas = new List<Linea>();
            var palabras = 0;
            foreach (var pagina in documento.GetPages())
            {
                List<Word> delaPagina;
                try { delaPagina = pagina.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList(); }
                catch (Exception ex) { throw new clsValidationFailedException("PDF_INVALIDO", $"No se pudo leer el texto de la página {pagina.Number}: {ex.Message}"); }

                palabras += delaPagina.Count;
                lineas.AddRange(LineasDeLaPagina(pagina.Number, delaPagina));
                if (lineas.Count > MaxLineas) break;
            }

            if (palabras < MinPalabras)
                throw new clsValidationFailedException("PDF_SIN_TEXTO",
                    "El PDF no trae texto que se pueda leer (parece una imagen escaneada). Súbelo como Excel o como un PDF con texto seleccionable.");

            QuitarEncabezadosYPiesRepetidos(lineas, documento.NumberOfPages);
            var columnas = DetectarColumnas(lineas);

            var filas = lineas.Take(MaxLineas).Select(l => FilaDe(l, columnas)).ToArray();
            return [new clsHojaCruda(NombreDeLaHoja, oculta: false, filas)];
        }
    }

    // ---------------------------------------------------------------- líneas y celdas

    private static List<Linea> LineasDeLaPagina(int numeroDePagina, List<Word> palabras)
    {
        if (palabras.Count == 0) return [];

        var alturas = palabras.Select(w => w.BoundingBox.Height).Where(h => h > 0).OrderBy(h => h).ToList();
        var altura = alturas.Count == 0 ? 10 : alturas[alturas.Count / 2];
        var tolerancia = Math.Max(1.5, altura * ToleranciaDeLinea);
        var separacion = Math.Max(3.0, altura * SeparacionDeCeldas);

        // De arriba hacia abajo (en un PDF la Y crece hacia arriba).
        var ordenadas = palabras.OrderByDescending(w => (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2).ToList();
        var grupos = new List<(double Y, List<Word> Palabras)>();
        foreach (var w in ordenadas)
        {
            var y = (w.BoundingBox.Top + w.BoundingBox.Bottom) / 2;
            if (grupos.Count > 0 && Math.Abs(grupos[^1].Y - y) <= tolerancia) grupos[^1].Palabras.Add(w);
            else grupos.Add((y, [w]));
        }

        var lineas = new List<Linea>(grupos.Count);
        for (var i = 0; i < grupos.Count; i++)
        {
            var celdas = new List<Celda>();
            Celda? actual = null;
            foreach (var w in grupos[i].Palabras.OrderBy(p => p.BoundingBox.Left))
            {
                var texto = w.Text.Trim();
                if (actual is not null && w.BoundingBox.Left - actual.Derecha <= separacion)
                    actual = actual with { Derecha = Math.Max(actual.Derecha, w.BoundingBox.Right), Texto = actual.Texto + " " + texto };
                else
                {
                    if (actual is not null) celdas.Add(actual);
                    actual = new Celda(w.BoundingBox.Left, w.BoundingBox.Right, texto);
                }
            }
            if (actual is not null) celdas.Add(actual);
            lineas.Add(new Linea(numeroDePagina, i, celdas));
        }
        return lineas;
    }

    // ---------------------------------------------------------------- lo que se repite en cada página

    /// <summary>
    /// Quita de las primeras y últimas líneas de cada página lo que se repite en la mitad o más de las páginas: una línea de una sola celda que solo cambia en
    /// los dígitos (número de página, fecha) se borra siempre, y una línea idéntica (el título corrido o el encabezado de la tabla) se deja solo en la primera página.
    /// Las líneas con varias celdas nunca se comparan sin los dígitos: una fila de datos «Origen 1 · 10» no es un número de página.
    /// </summary>
    private static void QuitarEncabezadosYPiesRepetidos(List<Linea> lineas, int paginas)
    {
        if (paginas < 2) return;
        const int Borde = 3;
        var minimo = Math.Max(2, (int)Math.Ceiling(paginas * 0.5));

        static string SinDigitos(string t) => new(t.ToLowerInvariant().Select(c => char.IsDigit(c) ? '#' : c).ToArray());
        static string Clave(Linea l) => l.Celdas.Count == 1 ? "1|" + SinDigitos(l.Texto) : "n|" + l.Texto.ToLowerInvariant();

        var bordes = new List<Linea>();
        foreach (var delaPagina in lineas.GroupBy(l => l.Pagina).Select(g => g.OrderBy(l => l.Posicion).ToList()))
            bordes.AddRange(delaPagina.Take(Borde).Concat(delaPagina.Skip(Math.Max(Borde, delaPagina.Count - Borde))));

        var aQuitar = new HashSet<Linea>();
        foreach (var grupo in bordes.GroupBy(Clave).Where(g => g.Key.Length > 2 && g.Select(l => l.Pagina).Distinct().Count() >= minimo))
        {
            var ordenadas = grupo.OrderBy(l => l.Pagina).ThenBy(l => l.Posicion).ToList();
            var cambia = ordenadas.Select(l => l.Texto.ToLowerInvariant()).Distinct().Count() > 1;
            foreach (var l in cambia ? ordenadas : ordenadas.Skip(1)) aQuitar.Add(l);
        }
        lineas.RemoveAll(aQuitar.Contains);
    }

    // ---------------------------------------------------------------- columnas

    /// <summary>
    /// Las columnas salen de los huecos verticales que quedan vacíos en casi todas las líneas con varias celdas; se mide solo con esas líneas para que un título largo no las junte.
    /// </summary>
    private static List<(double Desde, double Hasta)> DetectarColumnas(List<Linea> lineas)
    {
        var tabulares = lineas.Where(l => l.Celdas.Count >= 2).ToList();
        if (tabulares.Count == 0) return [(0, double.MaxValue)];

        var minX = (int)Math.Floor(tabulares.Min(l => l.Celdas.Min(c => c.Izquierda)));
        var maxX = (int)Math.Ceiling(tabulares.Max(l => l.Celdas.Max(c => c.Derecha)));
        var ancho = Math.Max(1, maxX - minX + 1);
        var ocupacion = new int[ancho];
        foreach (var l in tabulares)
        {
            var marcadas = new bool[ancho];
            foreach (var c in l.Celdas)
                for (var x = (int)Math.Floor(c.Izquierda) - minX; x <= (int)Math.Ceiling(c.Derecha) - minX && x < ancho; x++)
                    if (x >= 0) marcadas[x] = true;
            for (var x = 0; x < ancho; x++) if (marcadas[x]) ocupacion[x]++;
        }

        var umbral = Math.Max(1, (int)Math.Round(tabulares.Count * ProporcionMinimaDeColumna));
        var columnas = new List<(double Desde, double Hasta)>();
        int? inicio = null;
        var huecos = 0;
        for (var x = 0; x < ancho; x++)
        {
            if (ocupacion[x] > umbral)
            {
                inicio ??= x;
                huecos = 0;
                continue;
            }
            if (inicio is null) continue;
            huecos++;
            if (huecos < HuecoMinimoEntreColumnas) continue;
            columnas.Add((minX + inicio.Value, minX + x - huecos));
            inicio = null;
            huecos = 0;
        }
        if (inicio is not null) columnas.Add((minX + inicio.Value, maxX));

        if (columnas.Count == 0) return [(0, double.MaxValue)];
        if (columnas.Count > MaxColumnas) columnas = [.. columnas.Take(MaxColumnas - 1), (columnas[MaxColumnas - 1].Desde, columnas[^1].Hasta)];

        // La primera columna también recibe lo que queda a su izquierda (títulos y párrafos) y la última lo que queda a su derecha.
        columnas[0] = (double.MinValue, columnas[0].Hasta);
        columnas[^1] = (columnas[^1].Desde, double.MaxValue);
        return columnas;
    }

    private static string[] FilaDe(Linea linea, List<(double Desde, double Hasta)> columnas)
    {
        var fila = new string[columnas.Count];
        Array.Fill(fila, string.Empty);
        foreach (var celda in linea.Celdas)
        {
            var i = columnas.FindIndex(c => celda.Izquierda >= c.Desde - 2 && celda.Izquierda <= c.Hasta + 2);
            if (i < 0) i = ColumnaMasCercana(celda.Izquierda, columnas);
            fila[i] = fila[i].Length == 0 ? celda.Texto : fila[i] + " " + celda.Texto;
        }
        return fila;
    }

    private static int ColumnaMasCercana(double x, List<(double Desde, double Hasta)> columnas)
    {
        var mejor = 0;
        var distancia = double.MaxValue;
        for (var i = 0; i < columnas.Count; i++)
        {
            var d = x < columnas[i].Desde ? columnas[i].Desde - x : x > columnas[i].Hasta ? x - columnas[i].Hasta : 0;
            if (d < distancia) (mejor, distancia) = (i, d);
        }
        return mejor;
    }
}
