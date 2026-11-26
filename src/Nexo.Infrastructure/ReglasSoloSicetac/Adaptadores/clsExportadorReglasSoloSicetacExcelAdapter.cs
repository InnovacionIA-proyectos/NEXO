using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;
using Nexo.Domain.Costeo.Entidades;
using ClosedXML.Excel;

namespace Nexo.Infrastructure.ReglasSoloSicetac.Adaptadores;

/// <summary>
/// Excel de descarga de las reglas "solo SICE-TAC": municipio, departamento y código DANE de origen y de destino, y el tipo de vehículo. Los códigos se
/// escriben como TEXTO (un DANE como "05001000" perdería el cero inicial si Excel lo tomara por número). Una regla antigua cuyo origen o destino no es un
/// código del catálogo sale con ese texto en el nombre y en el código, sin departamento.
/// </summary>
public sealed class clsExportadorReglasSoloSicetacExcelAdapter : IExportadorReglasSoloSicetacExcelPort
{
    public static readonly string[] Encabezados =
        ["Origen", "Departamento origen", "Código DANE origen", "Destino", "Departamento destino", "Código DANE destino", "Tipo de vehículo"];

    public (byte[] Contenido, string NombreArchivo) Generar(IReadOnlyList<clsReglaSoloSicetac> reglas, IReadOnlyDictionary<string, clsMunicipio> municipiosPorDane)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Reglas Solo SICE-TAC");

        for (var i = 0; i < Encabezados.Length; i++) ws.Cell(1, i + 1).Value = Encabezados[i];
        ws.Range(1, 1, 1, Encabezados.Length).Style.Font.SetBold()
            .Fill.SetBackgroundColor(XLColor.FromHtml("#E8EEF7"));

        (string Nombre, string Departamento) Extremo(string dane) =>
            municipiosPorDane.TryGetValue(clsTexto.Normalizar(dane), out var m) ? (m.Municipio, m.Departamento) : (dane, string.Empty);

        var fila = 2;
        foreach (var r in reglas.OrderBy(x => x.Origen).ThenBy(x => x.Destino).ThenBy(x => x.TipoVehiculo))
        {
            var (origen, departamentoOrigen) = Extremo(r.Origen);
            var (destino, departamentoDestino) = Extremo(r.Destino);
            ws.Cell(fila, 1).Value = origen;             // string = texto (no se reinterpreta como número)
            ws.Cell(fila, 2).Value = departamentoOrigen;
            ws.Cell(fila, 3).Value = r.Origen;
            ws.Cell(fila, 4).Value = destino;
            ws.Cell(fila, 5).Value = departamentoDestino;
            ws.Cell(fila, 6).Value = r.Destino;
            ws.Cell(fila, 7).Value = r.TipoVehiculo;
            fila++;
        }

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return (ms.ToArray(), $"reglas-solo-sicetac-{DateTime.UtcNow:yyyyMMdd}.xlsx");
    }
}
