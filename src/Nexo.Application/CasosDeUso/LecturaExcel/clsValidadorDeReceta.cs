using Nexo.Application.CasosDeUso.Solicitudes;

namespace Nexo.Application.CasosDeUso.LecturaExcel;

/// <summary>Errores (la receta no se puede ejecutar) y avisos (se ejecuta, pero algo no cuadra con el archivo).</summary>
public sealed record clsResultadoValidacionReceta(IReadOnlyList<string> Errores, IReadOnlyList<string> Avisos)
{
    public bool Valida => Errores.Count == 0;
}

/// <summary>
/// Revisa una receta antes de ejecutarla. Lo que propone la IA nunca se ejecuta sin pasar por aquí: posiciones fuera de rango, referencias mal
/// escritas o formas contradictorias se rechazan, y lo que el archivo ya no tiene (una hoja que cambió de nombre) se avisa.
/// </summary>
public static class clsValidadorDeReceta
{
    public const int MaxHojas = 60;
    public const int MaxFila = 100_000;
    public const int MaxNombre = 100;
    public const int MaxElementos = 100;

    public static clsResultadoValidacionReceta Validar(clsRecetaLectura? receta, IReadOnlyList<clsHojaCruda>? hojas = null)
    {
        var errores = new List<string>();
        var avisos = new List<string>();

        if (receta is null) return new([ "La receta no es un JSON válido." ], []);
        if (receta.Version != clsRecetaLectura.VersionActual) errores.Add($"La versión {receta.Version} de la receta no se conoce (se espera {clsRecetaLectura.VersionActual}).");
        if (receta.Hojas is null || receta.Hojas.Count == 0) errores.Add("La receta no trae ninguna hoja.");
        else if (receta.Hojas.Count > MaxHojas) errores.Add($"La receta trae más de {MaxHojas} hojas.");

        foreach (var h in receta.Hojas ?? [])
        {
            var cual = $"Hoja «{h.Hoja}»";
            if (string.IsNullOrWhiteSpace(h.Hoja) || h.Hoja.Length > 200) { errores.Add("Hay una hoja sin nombre (o con un nombre demasiado largo)."); continue; }
            if (!h.Usar) continue;

            foreach (var f in h.FilasEncabezado ?? []) if (f < 1 || f > MaxFila) errores.Add($"{cual}: la fila de encabezado {f} no es válida.");
            if ((h.FilasEncabezado?.Count ?? 0) > 10) errores.Add($"{cual}: demasiadas filas de encabezado.");
            if (h.PrimeraFila is < 1 or > MaxFila) errores.Add($"{cual}: la primera fila de datos no es válida.");
            if (h.UltimaFila is < 1 or > MaxFila) errores.Add($"{cual}: la última fila de datos no es válida.");
            if (h.PrimeraFila is { } pf && h.UltimaFila is { } uf && uf < pf) errores.Add($"{cual}: la última fila es anterior a la primera.");

            if (h.Columnas is not null && (h.Columnas.Count > MaxElementos || clsReferenciasA1.Columnas(h.Columnas) is null))
                errores.Add($"{cual}: las columnas no son válidas (usa letras como «C» o «C:F»).");

            if (h.Valores is null)
            {
                if (h.Etiquetas is { Count: > 0 }) errores.Add($"{cual}: las etiquetas solo se usan junto con valores (tabla cruzada).");
            }
            else
            {
                var v = h.Valores;
                if (v.Columnas is null || v.Columnas.Count == 0 || v.Columnas.Count > MaxElementos || clsReferenciasA1.Columnas(v.Columnas) is null)
                    errores.Add($"{cual}: las columnas de valores no son válidas.");
                if (v.Dimensiones is null || v.Dimensiones.Count == 0 || v.Dimensiones.Count > 5)
                    errores.Add($"{cual}: indica de 1 a 5 filas de títulos para las columnas de valores.");
                else
                    foreach (var d in v.Dimensiones)
                    {
                        if (d.Fila < 1 || d.Fila > MaxFila) errores.Add($"{cual}: la fila de títulos {d.Fila} no es válida.");
                        if (string.IsNullOrWhiteSpace(d.Nombre) || d.Nombre.Length > MaxNombre) errores.Add($"{cual}: cada fila de títulos necesita un nombre de hasta {MaxNombre} caracteres.");
                    }
                if (string.IsNullOrWhiteSpace(v.NombreValor) || v.NombreValor.Length > MaxNombre) errores.Add($"{cual}: el valor necesita un nombre de hasta {MaxNombre} caracteres.");
                if (h.Etiquetas is null or { Count: 0 }) errores.Add($"{cual}: una tabla cruzada necesita al menos una columna de etiquetas.");
                else
                    foreach (var e in h.Etiquetas)
                    {
                        if (clsReferenciasA1.ColumnaANumero(e.Columna) is null) errores.Add($"{cual}: la columna de etiquetas «{e.Columna}» no es válida.");
                        if (e.Nombre is { Length: > MaxNombre }) errores.Add($"{cual}: el nombre de una etiqueta es demasiado largo.");
                    }
                if (h.Etiquetas is not null && v.Columnas is not null && clsReferenciasA1.Columnas(v.Columnas) is { } vc
                    && h.Etiquetas.Select(e => clsReferenciasA1.ColumnaANumero(e.Columna)).Any(c => c is not null && vc.Contains(c.Value)))
                    errores.Add($"{cual}: una columna no puede ser etiqueta y valor a la vez.");
            }

            if (h.Seccion is not null)
            {
                if (clsReferenciasA1.ColumnaANumero(h.Seccion.Columna) is null) errores.Add($"{cual}: la columna de las secciones no es válida.");
                if (string.IsNullOrWhiteSpace(h.Seccion.Nombre) || h.Seccion.Nombre.Length > MaxNombre) errores.Add($"{cual}: las secciones necesitan un nombre.");
            }

            foreach (var c in h.Constantes ?? [])
            {
                if (string.IsNullOrWhiteSpace(c.Nombre) || c.Nombre.Length > MaxNombre) errores.Add($"{cual}: una constante no tiene nombre.");
                if (!c.Hoja && clsReferenciasA1.ACelda(c.Celda) is null) errores.Add($"{cual}: la celda «{c.Celda}» de la constante «{c.Nombre}» no es válida.");
            }

            ValidarSeparaciones(h, cual, errores);
        }

        if (hojas is not null && errores.Count == 0) Contrastar(receta, hojas, avisos);
        return new(errores, avisos);
    }

    public const int MaxSeparaciones = 20;
    public const int MaxPartes = 10;

    /// <summary>Las separaciones de columnas de una hoja: columna que se lee, separador que se entiende, nombres sin repetir ni chocar con otras columnas que la receta nombra.</summary>
    private static void ValidarSeparaciones(clsRecetaHoja h, string cual, List<string> errores)
    {
        if (h.Separar is null or { Count: 0 }) return;
        if (h.Separar.Count > MaxSeparaciones) { errores.Add($"{cual}: demasiadas columnas por separar (máximo {MaxSeparaciones})."); return; }

        // Las columnas que la tabla trae: las etiquetas en una tabla cruzada; las indicadas en «columnas» en una simple (sin ellas, el ejecutor revisa contra el archivo).
        IReadOnlyList<int>? disponibles = h.Valores is not null
            ? (h.Etiquetas ?? []).Select(e => clsReferenciasA1.ColumnaANumero(e.Columna)).OfType<int>().ToList()
            : h.Columnas is not null ? clsReferenciasA1.Columnas(h.Columnas) : null;

        // Nombres que la receta ya da a otras columnas de la tabla.
        string Clave(string n) => clsResolucionDeCatalogos.Normalizar(n);
        var ocupados = new HashSet<string>();
        foreach (var c in h.Constantes ?? []) if (!string.IsNullOrWhiteSpace(c.Nombre)) ocupados.Add(Clave(c.Nombre));
        if (h.Seccion is { Nombre: { } ns } && !string.IsNullOrWhiteSpace(ns)) ocupados.Add(Clave(ns));
        foreach (var e in h.Etiquetas ?? []) if (!string.IsNullOrWhiteSpace(e.Nombre)) ocupados.Add(Clave(e.Nombre));
        if (h.Valores is not null)
        {
            foreach (var d in h.Valores.Dimensiones ?? []) if (!string.IsNullOrWhiteSpace(d.Nombre)) ocupados.Add(Clave(d.Nombre));
            if (!string.IsNullOrWhiteSpace(h.Valores.NombreValor)) ocupados.Add(Clave(h.Valores.NombreValor));
        }

        var columnasVistas = new HashSet<int>();
        foreach (var s in h.Separar)
        {
            var que = $"{cual}: separar la columna «{s.Columna}»";
            var columna = clsReferenciasA1.ColumnaANumero(s.Columna);
            if (columna is null) { errores.Add($"{que}: la columna no es válida (usa una letra como «D»)."); continue; }
            if (!columnasVistas.Add(columna.Value)) errores.Add($"{que}: la columna aparece dos veces.");
            if (disponibles is not null && !disponibles.Contains(columna.Value))
                errores.Add($"{que}: esa columna no está entre las que se leen en esta hoja.");

            var separador = clsSeparadorDeTexto.Crear(s.Separador);
            if (separador is null) errores.Add($"{que}: el separador está vacío, es demasiado largo (máximo {clsSeparadorDeTexto.MaxLargoSeparador}) o no se entiende.");
            if (!clsSeparadorDeTexto.EsAparicionValida(s.Aparicion)) errores.Add($"{que}: la aparición debe ser «todas», «primera» o «ultima».");

            if (s.Nombres is null || s.Nombres.Count < 2 || s.Nombres.Count > MaxPartes)
            {
                errores.Add($"{que}: indica entre 2 y {MaxPartes} nombres para las partes.");
                continue;
            }
            if (separador?.SoloDosPartes == true && s.Nombres.Count != 2) errores.Add($"{que}: con paréntesis solo hay dos partes (lo de afuera y lo de adentro).");
            if (s.Nombres.Any(n => string.IsNullOrWhiteSpace(n) || n.Length > MaxNombre))
            {
                errores.Add($"{que}: cada parte necesita un nombre de hasta {MaxNombre} caracteres.");
                continue;
            }
            if (s.Nombres.Select(Clave).Distinct().Count() != s.Nombres.Count) errores.Add($"{que}: los nombres de las partes no se pueden repetir.");
            foreach (var n in s.Nombres.Where(n => ocupados.Contains(Clave(n))))
                errores.Add($"{que}: el nombre «{n}» ya lo usa otra columna de la hoja.");
            foreach (var n in s.Nombres) ocupados.Add(Clave(n));
        }
    }

    private static void Contrastar(clsRecetaLectura receta, IReadOnlyList<clsHojaCruda> hojas, List<string> avisos)
    {
        var nombres = hojas.Select(h => clsResolucionDeCatalogos.Normalizar(h.Nombre)).ToHashSet();
        foreach (var rh in receta.Hojas.Where(h => h.Usar && h.Hoja != "*"))
            if (!nombres.Contains(clsResolucionDeCatalogos.Normalizar(rh.Hoja)))
                avisos.Add($"La receta usa la hoja «{rh.Hoja}», que este archivo no tiene.");

        foreach (var hoja in hojas)
        {
            var rh = clsEjecutorDeReceta.EntradaDe(receta, hoja);
            if (rh is not { Usar: true }) continue;
            var filas = hoja.Filas;
            var cols = hoja.Columnas;
            if (rh.Trasponer) (filas, cols) = (cols, filas);

            foreach (var f in (rh.FilasEncabezado ?? []).Concat(rh.Valores?.Dimensiones?.Select(d => d.Fila) ?? []))
                if (f > filas) avisos.Add($"Hoja «{hoja.Nombre}»: la fila {f} no existe (la hoja tiene {filas} filas).");
            if (rh.PrimeraFila is { } p && p > filas) avisos.Add($"Hoja «{hoja.Nombre}»: la primera fila de datos ({p}) está después del final de la hoja.");
            foreach (var c in rh.Constantes ?? [])
                if (!c.Hoja && clsReferenciasA1.ACelda(c.Celda) is { } cel && (cel.Fila > filas || cel.Col > cols))
                    avisos.Add($"Hoja «{hoja.Nombre}»: la celda {c.Celda} (constante «{c.Nombre}») está fuera de la hoja.");
        }
    }
}
