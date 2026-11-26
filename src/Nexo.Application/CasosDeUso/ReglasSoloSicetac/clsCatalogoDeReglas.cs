using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac;

/// <summary>Los catálogos contra los que se valida una regla, cargados una vez por solicitud.</summary>
internal static class clsCatalogoDeReglas
{
    public static async Task<IReadOnlySet<string>> CodigosDaneAsync(IMunicipiosRepository municipios, CancellationToken ct) =>
        (await municipios.ListarAsync(ct)).Select(m => clsTexto.Normalizar(m.CodigoDane)).ToHashSet();

    public static async Task<IReadOnlySet<string>> CodigosVehiculoAsync(ITiposVehiculoPort tiposVehiculo, CancellationToken ct) =>
        (await tiposVehiculo.ListarAsync(ct)).Select(v => clsTexto.Normalizar(v.Codigo)).ToHashSet();
}
