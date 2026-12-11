using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac;

/// <summary>Los catálogos contra los que se valida una regla, cargados una vez por solicitud.</summary>
internal static class clsCatalogoDeReglas
{
    public static async Task<IReadOnlySet<string>> CodigosDaneAsync(IMunicipiosRepository municipios, CancellationToken ct) =>
        (await municipios.ListarAsync(ct)).Select(m => clsTexto.Normalizar(m.CodigoDane)).ToHashSet();

    /// <summary>Los códigos de vehículo de NEXO (<c>tbl_mapeo_vehiculo_tarifario</c>, el mismo catálogo de <c>GET /api/catalogos/vehiculos-nexo</c>): la línea siempre trae el código de NEXO (C2, 2L1, 3S2…), no el de SAP.</summary>
    public static async Task<IReadOnlySet<string>> CodigosVehiculoAsync(IVehiculosNexoPort vehiculosNexo, CancellationToken ct) =>
        (await vehiculosNexo.ListarCodigosAsync(ct)).Select(v => clsTexto.Normalizar(v.Codigo)).ToHashSet();
}
