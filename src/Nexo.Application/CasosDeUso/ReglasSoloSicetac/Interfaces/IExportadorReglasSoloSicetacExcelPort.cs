using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Costeo.Entidades;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;

/// <summary>Genera el Excel de las reglas cargadas con el municipio, el departamento y el código DANE de cada extremo, para editar y reimportar sin conversión.</summary>
public interface IExportadorReglasSoloSicetacExcelPort
{
    (byte[] Contenido, string NombreArchivo) Generar(IReadOnlyList<clsReglaSoloSicetac> reglas, IReadOnlyDictionary<string, clsMunicipio> municipiosPorDane);
}
