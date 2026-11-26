using Nexo.Application.CasosDeUso.ReglasSoloSicetac.DTOs;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.Common.Exceptions;
using ClosedXML.Excel;

namespace Nexo.Infrastructure.ReglasSoloSicetac.Adaptadores;

/// <summary>Lee el Excel de carga masiva de reglas "solo SICE-TAC" con ClosedXML.</summary>
public sealed class clsExcelReglasSoloSicetacAdapter : IExcelReglasSoloSicetacPort
{
    public IReadOnlyList<clsFilaReglaSoloSicetacDto> Leer(Stream archivo)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(archivo); }
        catch (Exception) { throw new clsValidationFailedException("EXCEL_INVALIDO", "No se pudo leer el archivo. Debe ser un Excel .xlsx válido."); }

        using (wb)
        {
            var ws = wb.Worksheets.FirstOrDefault(w => w.RangeUsed() is not null)
                ?? throw new clsValidationFailedException("EXCEL_SIN_DATOS", "El archivo no contiene datos.");
            var usado = ws.RangeUsed()!;
            var filas = usado.RowsUsed().ToList();
            static string Txt(IXLRangeRow r, int c) => r.Cell(c).GetString().Trim();
            static string Norm(string s) => s.Trim().ToUpperInvariant();

            // Columnas: por defecto Origen | Destino | Tipo de vehículo (1,2,3). Si la primera
            // fila parece encabezado, se mapea por su texto y los datos empiezan en la fila 2.
            int cOrigen = 1, cDestino = 2, cVeh = 3, primeraDataIdx = 0;
            var cols = usado.ColumnCount();
            var encabezado = filas.First();
            var pareceEncabezado = Enumerable.Range(1, cols)
                .Select(c => Norm(Txt(encabezado, c)))
                .Any(h => h.Contains("ORIGEN") || h.Contains("DESTINO") || h.Contains("VEHIC") || h.Contains("VEHÍC") || h.Contains("TIPO"));
            if (pareceEncabezado)
            {
                // Con las columnas de la exportación (Origen, Departamento origen, Código DANE origen...) manda la del código DANE; sin ella, la que se llama solo «Origen».
                int? daneOrigen = null, daneDestino = null;
                for (var c = 1; c <= cols; c++)
                {
                    var h = Norm(Txt(encabezado, c));
                    if (h.Contains("DEPARTAMENTO")) continue;
                    if (h.Contains("ORIGEN")) { if (h.Contains("DANE")) daneOrigen = c; else cOrigen = c; }
                    else if (h.Contains("DESTINO")) { if (h.Contains("DANE")) daneDestino = c; else cDestino = c; }
                    else if (h.Contains("VEHIC") || h.Contains("VEHÍC") || h.Contains("TIPO")) cVeh = c;
                }
                cOrigen = daneOrigen ?? cOrigen;
                cDestino = daneDestino ?? cDestino;
                primeraDataIdx = 1;
            }

            return filas.Skip(primeraDataIdx)
                .Select(f => new clsFilaReglaSoloSicetacDto(Txt(f, cOrigen), Txt(f, cDestino), Txt(f, cVeh)))
                .ToList();
        }
    }
}
