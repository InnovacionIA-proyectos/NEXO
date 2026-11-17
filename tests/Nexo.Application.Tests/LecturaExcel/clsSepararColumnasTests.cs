using Nexo.Application.CasosDeUso.LecturaExcel;
using Nexo.Application.CasosDeUso.Solicitudes;
using static Nexo.Application.Tests.LecturaExcel.clsHojasDePrueba;

namespace Nexo.Application.Tests.LecturaExcel;

/// <summary>
/// La operación «separar» de la receta: una columna con varios datos en cada celda pasa a ser varias columnas normales. La parte la ejecuta el código; una celda que no se
/// puede partir queda entera y se avisa, y una receta sin la operación se lee exactamente igual que antes.
/// </summary>
public class clsSepararColumnasTests
{
    private static clsRecetaLectura Receta(params clsRecetaHoja[] hojas) => new(clsRecetaLectura.VersionActual, hojas);

    private static clsRecetaSeparar Origen(string columna = "A") => new(columna, "-", ["Origen", "Destino"]);

    private static clsHojaCruda Rutas(params string[] filas) => Hoja("Rutas", ["RUTA|PESO", .. filas]);

    private static clsLecturaResultado Ejecutar(clsHojaCruda hoja, params clsRecetaSeparar[] separar) =>
        clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: separar)));

    // ---------------------------------------------------------------- lo que sale

    [Fact]
    public void Una_ruta_con_guion_sale_como_dos_columnas_Origen_y_Destino_en_el_lugar_de_la_original()
    {
        var r = Ejecutar(Rutas("MEDELLIN - BOGOTA|1000", "CALI - PASTO|2000"), Origen());

        var t = Assert.Single(r.Tablas);
        Assert.Equal(["Origen", "Destino", "PESO"], t.Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "1000"], t.Filas[0]);
        Assert.Equal(["CALI", "PASTO", "2000"], t.Filas[1]);
        Assert.Equal(2, t.TotalFilas);
        Assert.Empty(r.Avisos);
    }

    [Fact]
    public void El_equipo_con_vehiculo_y_contenedor_sale_como_Vehiculo_y_Contenedor()
    {
        var hoja = Hoja("Equipos", ["EQUIPO|TARIFA", "2S2 / 40HC|4500000", "3S3/20ST|3900000"]);

        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Equipos", FilasEncabezado: [1],
            Separar: [new clsRecetaSeparar("A", "/", ["Vehículo", "Contenedor"])])));

        Assert.Equal(["Vehículo", "Contenedor", "TARIFA"], r.Tablas[0].Encabezados);
        Assert.Equal(["2S2", "40HC", "4500000"], r.Tablas[0].Filas[0]);
        Assert.Equal(["3S3", "20ST", "3900000"], r.Tablas[0].Filas[1]);
    }

    [Fact]
    public void Las_dimensiones_en_una_celda_salen_como_Largo_Ancho_y_Alto()
    {
        var hoja = Hoja("Carga", ["MEDIDAS|PESO", "120x100x150|80"]);

        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Carga", FilasEncabezado: [1],
            Separar: [new clsRecetaSeparar("A", "x", ["Largo", "Ancho", "Alto"])])));

        Assert.Equal(["Largo", "Ancho", "Alto", "PESO"], r.Tablas[0].Encabezados);
        Assert.Equal(["120", "100", "150", "80"], r.Tablas[0].Filas[0]);
    }

    [Fact]
    public void El_salto_de_linea_y_el_parentesis_tambien_parten()
    {
        var hoja = Hoja("Lugares", ["RUTA|CIUDAD", "MEDELLIN\nBOGOTA|BOGOTÁ (CUNDINAMARCA)"]);

        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Lugares", FilasEncabezado: [1],
            Separar: [new clsRecetaSeparar("A", "\n", ["Origen", "Destino"]), new clsRecetaSeparar("B", "(", ["Ciudad", "Departamento"])])));

        Assert.Equal(["Origen", "Destino", "Ciudad", "Departamento"], r.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "BOGOTÁ", "CUNDINAMARCA"], r.Tablas[0].Filas[0]);
    }

    [Fact]
    public void Solo_se_parte_la_columna_indicada_aunque_otra_traiga_el_mismo_separador()
    {
        var hoja = Hoja("Rutas", ["RUTA|FECHA", "MEDELLIN - BOGOTA|12-10-2026"]);

        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [Origen("A")])));

        Assert.Equal(["Origen", "Destino", "FECHA"], r.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "12-10-2026"], r.Tablas[0].Filas[0]);
    }

    [Fact]
    public void Una_ruta_con_varias_paradas_sale_como_Origen_Parada_y_Destino()
    {
        var r = Ejecutar(Rutas("MEDELLIN - RIONEGRO - BOGOTA|1"), new clsRecetaSeparar("A", "-", ["Origen", "Parada", "Destino"]));

        Assert.Equal(["Origen", "Parada", "Destino", "PESO"], r.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN", "RIONEGRO", "BOGOTA", "1"], r.Tablas[0].Filas[0]);
    }

    [Fact]
    public void Una_palabra_como_separador_parte_por_la_aparicion_que_se_indica()
    {
        var r = Ejecutar(Rutas("SAN ANDRES Y PROVIDENCIA Y BOGOTA|1"), new clsRecetaSeparar("A", "y", ["Origen", "Destino"], "ultima"));

        Assert.Equal(["SAN ANDRES Y PROVIDENCIA", "BOGOTA", "1"], r.Tablas[0].Filas[0]);
    }

    [Fact]
    public void Dos_columnas_se_pueden_separar_a_la_vez_y_la_hoja_sin_la_operacion_no_cambia()
    {
        var hoja = Hoja("Rutas", ["RUTA|EQUIPO|PESO", "MEDELLIN - BOGOTA|2S2 / 40HC|1000"]);
        var sin = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1])));
        var con = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1],
            Separar: [Origen("A"), new clsRecetaSeparar("B", "/", ["Vehículo", "Contenedor"])])));

        Assert.Equal(["RUTA", "EQUIPO", "PESO"], sin.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN - BOGOTA", "2S2 / 40HC", "1000"], sin.Tablas[0].Filas[0]);
        Assert.Equal(["Origen", "Destino", "Vehículo", "Contenedor", "PESO"], con.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "2S2", "40HC", "1000"], con.Tablas[0].Filas[0]);
    }

    [Fact]
    public void Las_partes_separadas_se_resuelven_con_los_alias_de_vehiculo_y_de_contenedor()
    {
        var hoja = Hoja("Equipos", ["EQUIPO|TARIFA", "2S2 / 40HC|4500000"]);
        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Equipos", FilasEncabezado: [1],
            Separar: [new clsRecetaSeparar("A", "/", ["Vehículo", "Contenedor"])])));
        var (vehiculo, contenedor) = (r.Tablas[0].Filas[0][0], r.Tablas[0].Filas[0][1]);

        var aliasContenedor = new Dictionary<string, string> { ["40HC"] = "CNT40.HC", ["40 HC"] = "CNT40.HC" };
        var aliasVehiculo = new Dictionary<string, string> { ["2S2"] = "2S2" };
        var catalogo = new Moq.Mock<Nexo.Application.CasosDeUso.Solicitudes.Interfaces.IConfiguracionesVehiculoPort>();
        var (config, _) = clsResolucionDeCatalogos.ResolverVehiculo(vehiculo, null, new Dictionary<string, Nexo.Domain.Catalogos.Entidades.clsConfiguracionVehiculo>(), catalogo.Object, aliasVehiculo);

        Assert.Equal("CNT40.HC", clsResolucionDeCatalogos.ResolverClaseContenedor(contenedor, aliasContenedor));
        Assert.Equal(("2S2", true), (config!.TipoVehiculo, config.EsCatalogoOficial));
    }

    // ---------------------------------------------------------------- lo que no se puede partir

    [Fact]
    public void Una_celda_sin_el_separador_o_con_mas_partes_queda_entera_en_la_primera_columna_y_se_avisa_con_su_fila()
    {
        var r = Ejecutar(
            Rutas("MEDELLIN - BOGOTA|1", "SOLO UNA CIUDAD|2", "A - B - C|3", "CALI - PASTO|4"), Origen());

        var t = Assert.Single(r.Tablas);
        Assert.Equal(["MEDELLIN", "BOGOTA", "1"], t.Filas[0]);
        Assert.Equal(["SOLO UNA CIUDAD", "", "2"], t.Filas[1]);
        Assert.Equal(["A - B - C", "", "3"], t.Filas[2]);
        Assert.Equal(["CALI", "PASTO", "4"], t.Filas[3]);
        var aviso = Assert.Single(r.Avisos);
        Assert.Contains("2 celdas", aviso);
        Assert.Contains("filas 3, 4", aviso);
        Assert.Contains("quedaron enteras en «Origen»", aviso);
    }

    [Fact]
    public void Con_una_sola_celda_el_aviso_va_en_singular()
    {
        var r = Ejecutar(Rutas("MEDELLIN - BOGOTA|1", "SOLO UNA CIUDAD|2"), Origen());

        var aviso = Assert.Single(r.Avisos);
        Assert.Contains("1 celda de la columna A no se pudo separar", aviso);
        Assert.Contains("quedó entera en «Origen» (fila 3)", aviso);
    }

    [Fact]
    public void Una_celda_vacia_queda_vacia_en_todas_las_partes_y_no_se_avisa()
    {
        var r = Ejecutar(Rutas("MEDELLIN - BOGOTA|1", "|2"), Origen());

        Assert.Equal(["", "", "2"], r.Tablas[0].Filas[1]);
        Assert.Empty(r.Avisos);
    }

    [Fact]
    public void El_aviso_lista_unas_pocas_filas_y_cuenta_el_resto()
    {
        var r = Ejecutar(Rutas(Enumerable.Range(1, 8).Select(i => $"SIN SEPARADOR {i}|{i}").ToArray()), Origen());

        var aviso = Assert.Single(r.Avisos);
        Assert.Contains("8 celdas", aviso);
        Assert.Contains("filas 2, 3, 4, 5, 6 y 3 más", aviso);
    }

    [Fact]
    public void Una_columna_que_no_esta_en_la_tabla_se_deja_como_esta_y_se_avisa()
    {
        var r = Ejecutar(Rutas("MEDELLIN - BOGOTA|1"), Origen("Z"));

        Assert.Equal(["RUTA", "PESO"], r.Tablas[0].Encabezados);
        Assert.Contains(r.Avisos, a => a.Contains("la columna Z") && a.Contains("se dejó como está"));
    }

    [Fact]
    public void Una_parte_con_el_nombre_de_otra_columna_se_distingue_con_un_numero_y_se_avisa()
    {
        var hoja = Hoja("Rutas", ["RUTA|Origen", "MEDELLIN - BOGOTA|X"]);

        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [Origen("A")])));

        Assert.Equal(["Origen (2)", "Destino", "Origen"], r.Tablas[0].Encabezados);
        Assert.Contains(r.Avisos, a => a.Contains("«Origen (2)»"));
    }

    // ---------------------------------------------------------------- otras formas de receta

    [Fact]
    public void En_una_tabla_cruzada_se_separa_una_de_las_etiquetas()
    {
        var hoja = Hoja("Cruzada", ["RUTA|Turbo|Sencillo", "MEDELLIN - BOGOTA|100|90"]);
        var receta = Receta(new clsRecetaHoja("Cruzada", FilasEncabezado: [1],
            Etiquetas: [new clsRecetaEtiqueta("A", "Ruta")],
            Valores: new clsRecetaValores(["B:C"], [new clsRecetaDimension(1, "Vehículo")], "Tarifa", OmitirVacios: true),
            Separar: [Origen("A")]));

        var r = clsEjecutorDeReceta.Ejecutar([hoja], receta);

        Assert.Equal(["Origen", "Destino", "Vehículo", "Tarifa"], r.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "Turbo", "100"], r.Tablas[0].Filas[0]);
        Assert.Equal(["MEDELLIN", "BOGOTA", "Sencillo", "90"], r.Tablas[0].Filas[1]);
    }

    [Fact]
    public void Con_las_hojas_unidas_cada_una_se_separa_y_salen_en_una_sola_tabla()
    {
        var a = Hoja("Enero", ["RUTA|PESO", "MEDELLIN - BOGOTA|1"]);
        var b = Hoja("Febrero", ["RUTA|PESO", "CALI - PASTO|2"]);

        var r = clsEjecutorDeReceta.Ejecutar([a, b], new clsRecetaLectura(clsRecetaLectura.VersionActual,
            [new clsRecetaHoja("*", FilasEncabezado: [1], Separar: [Origen("A")])], Unir: true));

        var t = Assert.Single(r.Tablas);
        Assert.Equal(["Origen", "Destino", "PESO"], t.Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "1"], t.Filas[0]);
        Assert.Equal(["CALI", "PASTO", "2"], t.Filas[1]);
    }

    [Fact]
    public void Con_los_datos_traspuestos_las_posiciones_son_sobre_la_hoja_ya_traspuesta()
    {
        var hoja = Hoja("Vertical", ["RUTA|MEDELLIN - BOGOTA|CALI - PASTO", "PESO|1|2"]);

        var r = clsEjecutorDeReceta.Ejecutar([hoja], Receta(new clsRecetaHoja("Vertical", Trasponer: true, FilasEncabezado: [1], Separar: [Origen("A")])));

        Assert.Equal(["Origen", "Destino", "PESO"], r.Tablas[0].Encabezados);
        Assert.Equal(["MEDELLIN", "BOGOTA", "1"], r.Tablas[0].Filas[0]);
    }

    // ---------------------------------------------------------------- la receta serializada

    [Fact]
    public void Una_receta_sin_separar_se_serializa_igual_que_siempre_y_una_con_separar_viaja_completa()
    {
        var antes = Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1]));
        Assert.DoesNotContain("separar", antes.ASerializado());

        var con = Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [new clsRecetaSeparar("A", "-", ["Origen", "Destino"], "primera")]));
        var json = con.ASerializado();
        Assert.Contains("\"separar\":[{\"columna\":\"A\",\"separador\":\"-\",\"nombres\":[\"Origen\",\"Destino\"],\"aparicion\":\"primera\"}]", json);

        var de_vuelta = clsRecetaLectura.Deserializar(json)!;
        Assert.Equal(json, de_vuelta.ASerializado());
        Assert.Equal(["Origen", "Destino"], de_vuelta.Hojas[0].Separar![0].Nombres);
    }

    [Fact]
    public void Una_receta_guardada_antes_de_esta_operacion_se_lee_sin_separar()
    {
        var vieja = clsRecetaLectura.Deserializar("""{"version":1,"hojas":[{"hoja":"Rutas","filasEncabezado":[1]}]}""")!;

        Assert.Null(vieja.Hojas[0].Separar);
        Assert.True(clsValidadorDeReceta.Validar(vieja).Valida);
    }

    [Fact]
    public void El_esquema_que_recibe_la_IA_incluye_separar_y_las_instrucciones_lo_explican()
    {
        var esquema = clsPromptReceta.EsquemaDeSalida();

        Assert.Contains("\"separar\"", esquema);
        Assert.Contains("\"aparicion\"", esquema);
        Assert.Contains("\"separar\"", clsPromptReceta.Instrucciones());
        Assert.Contains("MEDELLIN - BOGOTA", clsPromptReceta.Instrucciones());
    }

    [Fact]
    public void La_respuesta_de_la_IA_con_separar_se_interpreta_y_se_ejecuta()
    {
        const string respuesta = """
            {"receta":{"version":1,"hojas":[{"hoja":"Rutas","usar":true,"trasponer":false,"filasEncabezado":[1],"primeraFila":null,"ultimaFila":null,"hastaPrimeraFilaVacia":false,
            "columnas":null,"etiquetas":null,"valores":null,"seccion":null,"constantes":null,
            "separar":[{"columna":"A","separador":"-","nombres":["Origen","Destino"],"aparicion":null}]}],"unir":false,"notas":null},
            "resumen":"La columna RUTA trae origen y destino.","dudas":[]}
            """;

        var interpretada = clsPromptReceta.Interpretar(respuesta)!.Value;
        var r = clsEjecutorDeReceta.Ejecutar([Rutas("MEDELLIN - BOGOTA|1")], interpretada.Receta!);

        Assert.Equal(["Origen", "Destino", "PESO"], r.Tablas[0].Encabezados);
    }

    // ---------------------------------------------------------------- el validador

    private static IReadOnlyList<string> Errores(clsRecetaHoja hoja) => clsValidadorDeReceta.Validar(Receta(hoja)).Errores;

    [Fact]
    public void Una_separacion_bien_hecha_es_valida()
    {
        Assert.True(clsValidadorDeReceta.Validar(Receta(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [Origen()]))).Valida);
    }

    [Theory]
    [InlineData("1", "-", "Origen,Destino", "la columna no es válida")]
    [InlineData("", "-", "Origen,Destino", "la columna no es válida")]
    [InlineData("A", "", "Origen,Destino", "separador")]
    [InlineData("A", "   ", "Origen,Destino", "separador")]
    [InlineData("A", "-", "Origen", "entre 2 y")]
    [InlineData("A", "-", "", "entre 2 y")]
    [InlineData("A", "-", "Origen,origen", "no se pueden repetir")]
    [InlineData("A", "-", "Origen, ", "necesita un nombre")]
    [InlineData("A", "(", "Uno,Dos,Tres", "con paréntesis solo hay dos partes")]
    public void Una_separacion_mal_hecha_se_rechaza_con_el_motivo(string columna, string separador, string nombres, string motivo)
    {
        var lista = nombres.Length == 0 ? new List<string>() : nombres.Split(',').ToList();

        var errores = Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [new clsRecetaSeparar(columna, separador, lista)]));

        Assert.Contains(errores, e => e.Contains(motivo));
    }

    [Fact]
    public void No_se_puede_separar_dos_veces_la_misma_columna_ni_con_una_aparicion_desconocida()
    {
        var doble = Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [Origen(), new clsRecetaSeparar("A", "/", ["Uno", "Dos"])]));
        var aparicion = Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: [new clsRecetaSeparar("A", "y", ["Uno", "Dos"], "segunda")]));

        Assert.Contains(doble, e => e.Contains("aparece dos veces"));
        Assert.Contains(aparicion, e => e.Contains("aparición"));
    }

    [Fact]
    public void Los_nombres_no_pueden_chocar_con_los_de_otras_columnas_que_la_receta_nombra()
    {
        var errores = Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1],
            Constantes: [new clsRecetaConstante("Destino", Hoja: true)],
            Separar: [Origen(), new clsRecetaSeparar("B", "/", ["Origen", "Otro"])]));

        Assert.Contains(errores, e => e.Contains("«Destino» ya lo usa otra columna"));
        Assert.Contains(errores, e => e.Contains("«Origen» ya lo usa otra columna"));
    }

    [Fact]
    public void La_columna_a_separar_tiene_que_estar_entre_las_que_se_leen()
    {
        var simple = Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Columnas: ["B:C"], Separar: [Origen("A")]));
        var cruzada = Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1],
            Etiquetas: [new clsRecetaEtiqueta("A")], Valores: new clsRecetaValores(["C:D"], [new clsRecetaDimension(1, "Vehículo")]),
            Separar: [Origen("B")]));

        Assert.Contains(simple, e => e.Contains("no está entre las que se leen"));
        Assert.Contains(cruzada, e => e.Contains("no está entre las que se leen"));
    }

    [Fact]
    public void Demasiadas_separaciones_en_una_hoja_se_rechazan()
    {
        var muchas = Enumerable.Range(0, clsValidadorDeReceta.MaxSeparaciones + 1)
            .Select(i => new clsRecetaSeparar(clsReferenciasA1.NumeroAColumna(i + 1), "-", [$"A{i}", $"B{i}"])).ToList();

        Assert.Contains(Errores(new clsRecetaHoja("Rutas", FilasEncabezado: [1], Separar: muchas)), e => e.Contains("demasiadas columnas"));
    }
}
