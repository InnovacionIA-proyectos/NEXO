using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Domain.Enums;
using static Nexo.Application.CasosDeUso.Solicitudes.clsResolucionDeCatalogos;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>
/// La carrocería de una línea. Se guarda en la línea aunque no tenga vehículo (la configuración de vehículo solo existe cuando hay tipo de vehículo) y se lee de ella
/// y, si está vacía, de su configuración. En Contenedor siempre es PORTACONTENEDORES.
/// </summary>
public static class clsCarroceriaDeLinea
{
    public const string Portacontenedores = "PORTACONTENEDORES";
    public const int MaxCaracteres = 100;

    public static bool EsContenedor(ClaseViaje? claseViaje) => claseViaje == ClaseViaje.Contenedor;

    /// <summary>
    /// El código del catálogo cuando el texto es el código o el nombre de una carrocería (sin tildes ni mayúsculas: «Furgón» → FURGON); si no, el texto limpio en mayúsculas y sin tildes.
    /// Null si no vino nada.
    /// </summary>
    public static string? Resolver(string? texto, IReadOnlyList<clsCarroceriaDelCatalogo>? catalogo)
    {
        var limpio = Limpiar(texto);
        if (limpio is null) return null;

        var buscado = Normalizar(limpio);
        var delCatalogo = catalogo?.FirstOrDefault(c => Normalizar(c.Codigo) == buscado || Normalizar(c.Nombre) == buscado);
        var codigo = delCatalogo?.Codigo.Trim() ?? SinTildes(limpio).ToUpperInvariant();
        return codigo.Length <= MaxCaracteres ? codigo : codigo[..MaxCaracteres];
    }

    /// <summary>La carrocería que se guarda en la línea: la recibida, o PORTACONTENEDORES si la línea es de Contenedor (sin importar lo que llegue).</summary>
    public static string? ParaGuardar(ClaseViaje? claseViaje, string? recibida, IReadOnlyList<clsCarroceriaDelCatalogo>? catalogo) =>
        EsContenedor(claseViaje) ? Portacontenedores : Resolver(recibida, catalogo);

    /// <summary>La carrocería con la que se costea: la de la línea y, si está vacía, la de su configuración de vehículo.</summary>
    public static string? Efectiva(string? deLaLinea, string? deLaConfiguracion) => Limpiar(deLaLinea) ?? Limpiar(deLaConfiguracion);
}
