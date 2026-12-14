using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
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

/// <param name="ClienteId">El cliente de las líneas: su diccionario va antes que los alias generales. Sin él, se resuelve solo con los alias y el catálogo.</param>
public sealed record clsResolverCatalogosDeLineasCommand(IReadOnlyList<clsResolverCatalogoLineaInput> Lineas, Guid? ClienteId = null)
    : ICommand<IReadOnlyList<clsCatalogoLineaResueltoDto>>;

/// <summary>Resuelve texto libre (origen/destino/vehículo) a RutaId/ConfigVehiculoId creando lo que falte, SIN crear solicitud; alimenta a lineas:bulk, que exige estos ids ya resueltos.</summary>
public sealed class clsResolverCatalogosDeLineasCommandHandler(
    IRutasCatalogoPort rutasCatalogo, IConfiguracionesVehiculoPort vehiculosCatalogo, IAliasCatalogoPort aliasCatalogo,
    IVehiculosNexoPort vehiculosNexo, IMunicipiosRepository municipiosCatalogo, IUnitOfWork uow, IDiccionarioClienteRepository diccionarioCliente)
    : ICommandHandler<clsResolverCatalogosDeLineasCommand, IReadOnlyList<clsCatalogoLineaResueltoDto>>
{
    public async Task<IReadOnlyList<clsCatalogoLineaResueltoDto>> Handle(
        clsResolverCatalogosDeLineasCommand command, CancellationToken ct = default)
    {
        if (command.Lineas.Count == 0)
            throw new clsValidationFailedException("SIN_LINEAS", "Debe enviar al menos una línea a resolver.");

        var rutas = await rutasCatalogo.ListarAsync(ct);
        var rutasPorClave = clsResolucionDeCatalogos.IndexarRutasPorClave(rutas);

        var vehiculos = await vehiculosCatalogo.ListarAsync(ct);
        var vehiculosPorClave = clsResolucionDeCatalogos.IndexarVehiculosPorClave(vehiculos);
        var oficialidad = await Catalogos.clsOficialidadDeVehiculos.CargarAsync(vehiculosNexo, ct);
        var delCliente = await clsTraduccionDelCliente.CargarAsync(diccionarioCliente, command.ClienteId, ct);
        var aliasVehiculo = delCliente.AliasDeVehiculo(await aliasCatalogo.MapaActivoAsync(clsAliasElemento.TipoVehiculo, ct), oficialidad);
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
            var carroceria = delCliente.CarroceriaDeLinea(lr.Carroceria);
            var (vehiculo, vehiculoCreado) = clsResolucionDeCatalogos.ResolverVehiculo(
                lr.TipoVehiculo, carroceria, vehiculosPorClave, vehiculosCatalogo, aliasVehiculo, oficialidad);

            resultado.Add(new clsCatalogoLineaResueltoDto(i, ruta.Id, vehiculo?.Id, rutaCreada, vehiculoCreado, clsCarroceriaDeLinea.Resolver(carroceria, carrocerias)));
        }

        await uow.SaveChangesAsync(ct);
        return resultado;
    }
}
