using Nexo.Application.CasosDeUso.LecturaExcel;
using Nexo.Application.Common.Exceptions;
using Nexo.Infrastructure.Solicitudes.Adaptadores;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Nexo.Api.Tests;

/// <summary>El lector local de PDF con texto: filas, columnas, lo que se repite en cada página y los PDF que no se pueden leer.</summary>
public class clsLectorDePdfTests
{
    private static readonly double[] ColumnasX = [50, 200, 350, 480];

    private static clsHojaCruda Leer(byte[] pdf) => Assert.Single(clsLectorDePdf.Leer(new MemoryStream(pdf)));

    private static string[][] Filas(clsHojaCruda hoja) =>
        Enumerable.Range(1, hoja.Filas).Select(f => Enumerable.Range(1, hoja.Columnas).Select(c => hoja.Valor(f, c)).ToArray()).ToArray();

    /// <summary>Una tabla de cuatro columnas repartida en <paramref name="paginas"/> páginas, con título y pie corridos y el encabezado repetido en cada una.</summary>
    private static byte[] TablaEnVariasPaginas(int paginas, int filasPorPagina)
    {
        var b = new PdfDocumentBuilder();
        var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
        var n = 0;
        for (var p = 1; p <= paginas; p++)
        {
            var pagina = b.AddPage(595, 842);
            pagina.AddText("Licitacion de transporte ACME 2026", 12, new PdfPoint(50, 810), fuente);
            string[] encabezado = ["Origen", "Destino", "Vehiculo", "Peso"];
            for (var c = 0; c < 4; c++) pagina.AddText(encabezado[c], 10, new PdfPoint(ColumnasX[c], 780), fuente);
            for (var f = 0; f < filasPorPagina; f++)
            {
                n++;
                string[] celdas = [$"Origen {n}", "Puerto de Buenaventura", "Tractomula 3S3", $"{n * 10}"];
                for (var c = 0; c < 4; c++) pagina.AddText(celdas[c], 10, new PdfPoint(ColumnasX[c], 760 - f * 14), fuente);
            }
            pagina.AddText($"Pagina {p} de {paginas}", 9, new PdfPoint(250, 30), fuente);
        }
        return b.Build();
    }

    [Fact]
    public void Una_tabla_de_varias_paginas_queda_en_una_sola_hoja_sin_el_titulo_el_pie_ni_los_encabezados_repetidos()
    {
        var hoja = Leer(TablaEnVariasPaginas(paginas: 3, filasPorPagina: 30));

        Assert.Equal("PDF", hoja.Nombre);
        var filas = Filas(hoja);
        Assert.Equal(1, filas.Count(f => f.Any(c => c == "Origen")));
        Assert.Equal(1, filas.Count(f => f.Any(c => c.StartsWith("Licitacion"))));
        Assert.DoesNotContain(filas, f => f.Any(c => c.StartsWith("Pagina")));
        var datos = filas.Where(f => f[0].StartsWith("Origen ")).ToArray();
        Assert.Equal(90, datos.Length);
        Assert.Equal(new[] { "Origen 1", "Puerto de Buenaventura", "Tractomula 3S3", "10" }, datos[0]);
        Assert.Equal(new[] { "Origen 90", "Puerto de Buenaventura", "Tractomula 3S3", "900" }, datos[^1]);
    }

    [Fact]
    public void Un_texto_de_varias_palabras_en_una_celda_no_se_parte_en_columnas()
    {
        var hoja = Leer(TablaEnVariasPaginas(paginas: 1, filasPorPagina: 3));

        Assert.Equal(4, hoja.Columnas);
        Assert.All(Filas(hoja).Where(f => f[0].StartsWith("Origen ")), f => Assert.Equal("Puerto de Buenaventura", f[1]));
    }

    [Fact]
    public void Un_PDF_de_solo_texto_corrido_se_lee_como_una_columna()
    {
        var b = new PdfDocumentBuilder();
        var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
        var pagina = b.AddPage(595, 842);
        for (var i = 0; i < 6; i++)
            pagina.AddText($"El transportista debe cumplir las condiciones del pliego en el numeral {i + 1}.", 10, new PdfPoint(50, 780 - i * 14), fuente);

        var hoja = Leer(b.Build());

        Assert.Equal(1, hoja.Columnas);
        Assert.Equal(6, hoja.Filas);
    }

    [Fact]
    public void Un_PDF_sin_texto_es_un_error_claro_porque_es_una_imagen()
    {
        var b = new PdfDocumentBuilder();
        b.AddPage(595, 842);

        var ex = Assert.Throws<clsValidationFailedException>(() => clsLectorDePdf.Leer(new MemoryStream(b.Build())));

        Assert.Equal("PDF_SIN_TEXTO", ex.Code);
    }

    [Fact]
    public void Un_PDF_dañado_es_un_error_claro()
    {
        var ex = Assert.Throws<clsValidationFailedException>(() => clsLectorDePdf.Leer(new MemoryStream("%PDF-1.4 esto no es un pdf"u8.ToArray())));

        Assert.Equal("PDF_INVALIDO", ex.Code);
    }

    [Fact]
    public void Un_PDF_con_demasiadas_paginas_se_rechaza_antes_de_leerlo()
    {
        var b = new PdfDocumentBuilder();
        var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
        for (var i = 0; i <= clsLectorDePdf.MaxPaginas; i++)
            b.AddPage(595, 842).AddText("pagina", 10, new PdfPoint(50, 800), fuente);

        var ex = Assert.Throws<clsValidationFailedException>(() => clsLectorDePdf.Leer(new MemoryStream(b.Build())));

        Assert.Equal("PDF_DEMASIADAS_PAGINAS", ex.Code);
    }

    [Fact]
    public void Se_reconoce_un_PDF_por_su_contenido()
    {
        Assert.True(clsLectorDePdf.EsPdf("%PDF-1.7"u8));
        Assert.False(clsLectorDePdf.EsPdf("PK\u0003\u0004"u8));
        Assert.False(clsLectorDePdf.EsPdf("%PD"u8));
    }
}
