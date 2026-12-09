using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.LecturaExcel;

/// <summary>
/// Las hojas del archivo que la persona escogió usar al leer su estructura: se validan contra el archivo, son las únicas que ve la IA y la receta que sale deja las demás sin usar.
/// Los nombres se comparan sin mayúsculas, tildes ni espacios de más.
/// </summary>
public static class clsHojasElegidas
{
    /// <summary>
    /// Las hojas del archivo que corresponden a los nombres pedidos, en el orden del archivo. Los nombres vacíos y los repetidos se ignoran; si no queda ninguno devuelve null
    /// (como si no se hubiera pedido ninguna).
    /// </summary>
    /// <exception cref="clsValidationFailedException"><c>HOJA_NO_EXISTE</c> si alguna hoja pedida no está en el archivo.</exception>
    public static IReadOnlyList<clsHojaCruda>? Resolver(IReadOnlyList<string>? pedidas, IReadOnlyList<clsHojaCruda> hojas)
    {
        var nombres = new List<(string Normalizado, string Original)>();
        foreach (var pedida in pedidas ?? [])
        {
            var limpia = clsTexto.Limpiar(pedida);
            if (limpia is null) continue;
            var normalizado = clsResolucionDeCatalogos.Normalizar(limpia);
            if (normalizado.Length == 0 || nombres.Any(n => n.Normalizado == normalizado)) continue;
            nombres.Add((normalizado, limpia));
        }
        if (nombres.Count == 0) return null;

        var delArchivo = hojas.Select(h => clsResolucionDeCatalogos.Normalizar(h.Nombre)).ToHashSet();
        var faltan = nombres.Where(n => !delArchivo.Contains(n.Normalizado)).Select(n => $"«{n.Original}»").ToList();
        if (faltan.Count == 1)
            throw new clsValidationFailedException("HOJA_NO_EXISTE", $"La hoja {faltan[0]} no está en el archivo.");
        if (faltan.Count > 1)
            throw new clsValidationFailedException("HOJA_NO_EXISTE", $"Estas hojas no están en el archivo: {string.Join(", ", faltan)}.");

        var elegidas = nombres.Select(n => n.Normalizado).ToHashSet();
        return hojas.Where(h => elegidas.Contains(clsResolucionDeCatalogos.Normalizar(h.Nombre))).ToList();
    }

    /// <summary>La receta lee todas las hojas elegidas: cada una tiene una entrada (propia o el comodín <c>*</c>) con <c>usar</c> en true.</summary>
    public static bool LeeTodas(clsRecetaLectura receta, IReadOnlyList<clsHojaCruda> elegidas) =>
        elegidas.All(h => clsEjecutorDeReceta.EntradaDe(receta, h) is { Usar: true });

    /// <summary>
    /// La receta con <c>usar: false</c> en las hojas no elegidas que leería. Si tenía una entrada propia para esa hoja se reemplaza; si la leería por el comodín <c>*</c>
    /// se agrega una entrada propia y el comodín se deja como está. Las hojas elegidas quedan como las dejó la receta.
    /// </summary>
    public static clsRecetaLectura Restringir(clsRecetaLectura receta, IReadOnlyList<clsHojaCruda> hojas, IReadOnlyList<clsHojaCruda> elegidas)
    {
        var escogidas = elegidas.Select(h => h.Nombre).ToHashSet();
        var entradas = receta.Hojas.ToList();
        foreach (var hoja in hojas.Where(h => !escogidas.Contains(h.Nombre)))
        {
            if (clsEjecutorDeReceta.EntradaDe(receta, hoja) is not { Usar: true } entrada) continue;

            var apagada = entrada.Hoja.Trim() == "*" ? new clsRecetaHoja(hoja.Nombre, Usar: false) : new clsRecetaHoja(entrada.Hoja, Usar: false);
            var posicion = entradas.IndexOf(entrada);
            if (entrada.Hoja.Trim() == "*" || posicion < 0) entradas.Add(apagada);
            else entradas[posicion] = apagada;
        }
        return receta with { Hojas = entradas };
    }
}
