using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using ClosedXML.Excel;

namespace Nexo.Infrastructure.ReglasSoloSicetac.Adaptadores;

/// <summary>Plantilla Excel de reglas "solo SICE-TAC", con las mismas columnas que la exportación; <see cref="clsExcelReglasSoloSicetacAdapter"/> lee de ellas el código DANE y el tipo de vehículo.</summary>
public sealed class clsPlantillaReglasSoloSicetacAdapter : IPlantillaReglasSoloSicetacPort
{
    public (byte[] Contenido, string NombreArchivo) Generar()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Reglas Solo SICE-TAC");

        var encabezados = clsExportadorReglasSoloSicetacExcelAdapter.Encabezados;
        for (var i = 0; i < encabezados.Length; i++) ws.Cell(1, i + 1).Value = encabezados[i];
        ws.Range(1, 1, 1, encabezados.Length).Style.Font.SetBold()
            .Fill.SetBackgroundColor(XLColor.FromHtml("#E8EEF7"));

        // Fila de ejemplo: lo que se lee son los códigos DANE (texto, para conservar el cero inicial) y el tipo de vehículo del catálogo SAP;
        // el municipio y el departamento son para quien llena el archivo.
        ws.Cell(2, 1).Value = "MEDELLIN";
        ws.Cell(2, 2).Value = "ANTIOQUIA";
        ws.Cell(2, 3).Value = "05001000";
        ws.Cell(2, 4).Value = "BOGOTA, D.C.";
        ws.Cell(2, 5).Value = "BOGOTA, D.C.";
        ws.Cell(2, 6).Value = "11001000";
        ws.Cell(2, 7).Value = "3S3";

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return (ms.ToArray(), "plantilla-reglas-solo-sicetac.xlsx");
    }
}
