using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.DTOs;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.Interfaces;
using Nexo.Application.CasosDeUso.Biblioteca;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Domain.Enums;

namespace Nexo.Application.CasosDeUso.BibliotecaSapHistorico;

/// <summary>Tarifas de plaza (vigentes, tblSAPTarifas) de SAP TM.</summary>
public sealed record clsBuscarSapPlazaQuery(
    string? Q, int? LineaNegocio, string? TipoVehiculo, string? TipoCarroseria, int? ClaseViaje, int Top,
    int Page = 1, int? OrigenMunicipioId = null, int? DestinoMunicipioId = null) : IQuery<clsSapHistoricoResultDto>;

public sealed class clsBuscarSapPlazaQueryHandler(ISapHistoricoPort sap, IMunicipiosRepository municipios)
    : IQueryHandler<clsBuscarSapPlazaQuery, clsSapHistoricoResultDto>
{
    public async Task<clsSapHistoricoResultDto> Handle(clsBuscarSapPlazaQuery query, CancellationToken ct = default)
    {
        // El municipio se escoge del catálogo y de él salen sus códigos SAP: la tarifa debe tener EXACTAMENTE uno de ellos en ese extremo.
        IReadOnlyDictionary<int, Nexo.Domain.Catalogos.Entidades.clsMunicipio> catalogo = new Dictionary<int, Nexo.Domain.Catalogos.Entidades.clsMunicipio>();
        if (query.OrigenMunicipioId is not null || query.DestinoMunicipioId is not null)
            catalogo = (await municipios.ListarAsync(ct)).ToDictionary(m => m.Id);
        var origenes = clsFiltroDeRuta.ResolverSap(query.OrigenMunicipioId, catalogo, "origen");
        var destinos = clsFiltroDeRuta.ResolverSap(query.DestinoMunicipioId, catalogo, "destino");

        return await sap.BuscarPlazaAsync(
            query.Q, query.LineaNegocio, query.TipoVehiculo, query.TipoCarroseria, query.ClaseViaje, query.Top, query.Page, origenes, destinos, ct);
    }
}
