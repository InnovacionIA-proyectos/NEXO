using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>Una línea del formulario de texto libre, antes de tener RutaId/ConfigVehiculoId. Los ids de municipio (de <c>tbl_municipios</c>) son opcionales.</summary>
public sealed record clsResolverCatalogoLineaInput(
    string Origen, string Destino, string? TipoVehiculo, string? Carroceria, int? OrigenMunicipioId = null, int? DestinoMunicipioId = null);

/// <summary>Los IDs resueltos para una línea, en el mismo orden en que se enviaron.</summary>
public sealed record clsCatalogoLineaResueltoDto(
    int Indice, Guid RutaId, Guid? ConfigVehiculoId, bool RutaCreada, bool clsVehiculoCreado,
    /// <summary>La carrocería de la línea como se guarda (el código del catálogo, ej. FURGON), tenga o no vehículo; null si no vino. Se envía en <c>lineas:bulk</c>.</summary>
    string? Carroceria = null);

public sealed record clsResolverCatalogosDeLineasCommand(IReadOnlyList<clsResolverCatalogoLineaInput> Lineas)
    : ICommand<IReadOnlyList<clsCatalogoLineaResueltoDto>>;

/// <summary>Resuelve texto libre (origen/destino/vehículo) a RutaId/ConfigVehiculoId creando lo que falte, SIN crear solicitud; alimenta a lineas:bulk, que exige estos ids ya resueltos.</summary>
public sealed class clsResolverCatalogosDeLineasCommandHandler(
    IRutasCatalogoPort rutasCatalogo, IConfiguracionesVehiculoPort vehiculosCatalogo, IAliasCatalogoPort aliasCatalogo,
    IVehiculosNexoPort vehiculosNexo, IMunicipiosRepository municipiosCatalogo, IUnitOfWork uow)
    : ICommandHandler<clsResolverCatalogosDeLineasCommand, IReadOnlyList<clsCatalogoLineaResueltoDto>>
{
    public async Task<IReadOnlyList<clsCatalogoLineaResueltoDto>> Handle(
        clsResolverCatalogosDeLineasCommand command, CancellationToken ct = default)
    {
        if (command.Lineas.Count == 0)
            throw new clsValidationFailedException("SIN_LINEAS", "Debe enviar al menos una línea a resolver.");

        var rutas = await rutasCatalogo.ListarAsync(ct);
        var rutasPorClave = rutas.GroupBy(r => clsResolucionDeCatalogos.ClaveRuta(r.Origen, r.Destino))
            .ToDictionary(g => g.Key, g => g.First());

        var vehiculos = await vehiculosCatalogo.ListarAsync(ct);
        var vehiculosPorClave = clsResolucionDeCatalogos.IndexarVehiculosPorClave(vehiculos);
        var aliasVehiculo = await aliasCatalogo.MapaActivoAsync(clsAliasElemento.TipoVehiculo, ct);
        var oficialidad = await Catalogos.clsOficialidadDeVehiculos.CargarAsync(vehiculosNexo, ct);
        var carrocerias = await vehiculosNexo.ListarCatalogoDeCarroceriasAsync(ct);

        var municipios = await clsResolucionDeCatalogos.CargarMunicipiosAsync(
            municipiosCatalogo, command.Lineas.Select((l, i) => (i + 1, l.OrigenMunicipioId, l.DestinoMunicipioId)), ct);

        var resultado = new List<clsCatalogoLineaResueltoDto>(command.Lineas.Count);
        for (var i = 0; i < command.Lineas.Count; i++)
        {
            var lr = command.Lineas[i];
            if (string.IsNullOrWhiteSpace(lr.Origen) || string.IsNullOrWhiteSpace(lr.Destino))
                throw new clsValidationFailedException(
                    "ORIGEN_DESTINO_REQUERIDOS", $"La línea {i + 1} necesita origen y destino.");

            var (ruta, rutaCreada) = clsResolucionDeCatalogos.ResolverRuta(
                lr.Origen, lr.Destino, rutasPorClave, rutasCatalogo, lr.OrigenMunicipioId, lr.DestinoMunicipioId, municipios);
            var (vehiculo, vehiculoCreado) = clsResolucionDeCatalogos.ResolverVehiculo(
                lr.TipoVehiculo, lr.Carroceria, vehiculosPorClave, vehiculosCatalogo, aliasVehiculo, oficialidad);

            resultado.Add(new clsCatalogoLineaResueltoDto(i, ruta.Id, vehiculo?.Id, rutaCreada, vehiculoCreado, clsCarroceriaDeLinea.Resolver(lr.Carroceria, carrocerias)));
        }

        await uow.SaveChangesAsync(ct);
        return resultado;
    }
}
