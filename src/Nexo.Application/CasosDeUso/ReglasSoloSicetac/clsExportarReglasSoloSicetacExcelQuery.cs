using Nexo.Application.CasosDeUso.ReglasSoloSicetac.DTOs;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac;

/// <summary>Exporta a Excel las reglas "solo SICE-TAC" cargadas, con el nombre y el departamento de cada municipio además del código DANE; el archivo se puede editar y reimportar.</summary>
public sealed record clsExportarReglasSoloSicetacExcelQuery : IQuery<clsArchivoDto>;

public sealed class clsExportarReglasSoloSicetacExcelQueryHandler(
    IReglasSoloSicetacRepository reglas, IMunicipiosRepository municipios, IExportadorReglasSoloSicetacExcelPort exportador)
    : IQueryHandler<clsExportarReglasSoloSicetacExcelQuery, clsArchivoDto>
{
    public async Task<clsArchivoDto> Handle(clsExportarReglasSoloSicetacExcelQuery query, CancellationToken ct = default)
    {
        var lista = await reglas.ListarAsync(ct);

        // Un código DANE se repite entre Colombia, Ecuador y Venezuela: las reglas son siempre de rutas colombianas, así que se prefiere Colombia.
        var porDane = (await municipios.ListarAsync(ct))
            .GroupBy(m => clsTexto.Normalizar(m.CodigoDane))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault(m => m.Pais == "CO") ?? g.First());

        var (contenido, nombre) = exportador.Generar(lista, porDane);
        return new clsArchivoDto(contenido, nombre, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }
}
