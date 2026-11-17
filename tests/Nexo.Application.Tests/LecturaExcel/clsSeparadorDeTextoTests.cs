using Nexo.Application.CasosDeUso.LecturaExcel;

namespace Nexo.Application.Tests.LecturaExcel;

/// <summary>
/// Partir el texto de una celda por el separador que indica la persona: símbolos, variantes del guion, palabras, el salto de línea de la celda y el paréntesis.
/// Solo parte cuando sale exactamente el número de partes pedido y ninguna queda vacía; si no, no inventa nada.
/// </summary>
public class clsSeparadorDeTextoTests
{
    private static IReadOnlyList<string>? Partir(string texto, string separador, int partes = 2, string? aparicion = null) =>
        clsSeparadorDeTexto.Crear(separador)!.TryPartir(texto, partes, aparicion, out var r) ? r : null;

    // ---------------------------------------------------------------- símbolos

    [Theory]
    [InlineData("MEDELLIN - BOGOTA", "-", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN-BOGOTA", "-", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN – BOGOTA", "-", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN — BOGOTA", "-", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN - BOGOTA", "–", "MEDELLIN", "BOGOTA")]
    [InlineData("2S2 / 40HC", "/", "2S2", "40HC")]
    [InlineData("2S2/40HC", "/", "2S2", "40HC")]
    [InlineData("2S2 \\ 40HC", "\\", "2S2", "40HC")]
    [InlineData("A | B", "|", "A", "B")]
    [InlineData("RIONEGRO, ANTIOQUIA", ",", "RIONEGRO", "ANTIOQUIA")]
    [InlineData("A; B", ";", "A", "B")]
    [InlineData("A + B", "+", "A", "B")]
    [InlineData("A: B", ":", "A", "B")]
    [InlineData("MEDELLIN → BOGOTA", "→", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN > BOGOTA", ">", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN -> BOGOTA", ">", "MEDELLIN", "BOGOTA")]
    [InlineData("MEDELLIN → BOGOTA", ">", "MEDELLIN", "BOGOTA")]
    public void Los_simbolos_y_sus_variantes_parten_en_dos(string texto, string separador, string primera, string segunda)
    {
        Assert.Equal([primera, segunda], Partir(texto, separador));
    }

    [Fact]
    public void Con_espacios_a_los_lados_se_prefiere_ese_guion_porque_el_simple_puede_estar_dentro_de_un_nombre()
    {
        Assert.Equal(["SAN-ANDRES", "BOGOTA"], Partir("SAN-ANDRES - BOGOTA", "-"));
        Assert.Equal(["MEDELLIN", "BOGOTA-NORTE"], Partir("MEDELLIN - BOGOTA-NORTE", "-"));
    }

    [Fact]
    public void Si_la_persona_escribe_el_separador_con_espacios_solo_vale_con_espacios()
    {
        Assert.Equal(["MEDELLIN", "BOGOTA"], Partir("MEDELLIN - BOGOTA", " - "));
        Assert.Null(Partir("SAN-ANDRES", " - "));
    }

    [Fact]
    public void Una_fecha_no_se_parte_por_otro_separador_que_el_indicado()
    {
        Assert.Null(Partir("12/10/2026", "-"));
        Assert.Null(Partir("12-10-2026", "/"));
    }

    [Fact]
    public void Tres_partes_con_los_nombres_en_orden()
    {
        Assert.Equal(["MEDELLIN", "RIONEGRO", "BOGOTA"], Partir("MEDELLIN - RIONEGRO - BOGOTA", "-", partes: 3));
    }

    [Theory]
    [InlineData("120x100x150")]
    [InlineData("120 x 100 x 150")]
    [InlineData("120X100X150")]
    [InlineData("120 × 100 × 150")]
    public void Las_dimensiones_se_parten_por_la_x_entre_numeros(string texto)
    {
        Assert.Equal(["120", "100", "150"], Partir(texto, "x", partes: 3));
        Assert.Equal(["120", "100", "150"], Partir(texto, "X", partes: 3));
    }

    [Fact]
    public void La_x_dentro_de_una_palabra_no_parte()
    {
        Assert.Null(Partir("TEXTO LARGO", "x"));
    }

    // ---------------------------------------------------------------- palabras

    [Theory]
    [InlineData("MEDELLIN a BOGOTA", "a")]
    [InlineData("MEDELLIN A BOGOTA", "a")]
    [InlineData("MEDELLIN a BOGOTA", " A ")]
    [InlineData("MEDELLIN hacia BOGOTA", "hacia")]
    [InlineData("MEDELLIN HASTA BOGOTA", "Hasta")]
    [InlineData("MEDELLIN y BOGOTA", "y")]
    public void Una_palabra_parte_sin_importar_mayusculas_ni_los_espacios_que_se_escriban(string texto, string separador)
    {
        Assert.Equal(["MEDELLIN", "BOGOTA"], Partir(texto, separador));
    }

    [Fact]
    public void Una_palabra_solo_cuenta_si_esta_sola_y_no_dentro_de_un_nombre()
    {
        Assert.Null(Partir("BARRANQUILLA", "a"));
        Assert.Equal(["SAN ANDRES", "BOGOTA"], Partir("SAN ANDRES A BOGOTA", "a"));
        Assert.Null(Partir("BOGOTAHACIACALI", "hacia"));
    }

    [Fact]
    public void Con_varias_apariciones_de_la_palabra_la_persona_elige_cual()
    {
        const string texto = "SAN ANDRES Y PROVIDENCIA Y BOGOTA";

        Assert.Null(Partir(texto, "y"));
        Assert.Equal(["SAN ANDRES", "PROVIDENCIA Y BOGOTA"], Partir(texto, "y", aparicion: "primera"));
        Assert.Equal(["SAN ANDRES Y PROVIDENCIA", "BOGOTA"], Partir(texto, "y", aparicion: "ultima"));
        Assert.Equal(["SAN ANDRES Y PROVIDENCIA", "BOGOTA"], Partir(texto, "y", aparicion: "Última"));
    }

    [Fact]
    public void La_palabra_se_encuentra_aunque_el_texto_tenga_tildes_en_otra_parte()
    {
        Assert.Equal(["BOGOTÁ", "MEDELLÍN"], Partir("BOGOTÁ hasta MEDELLÍN", "hasta"));
    }

    // ---------------------------------------------------------------- salto de línea y paréntesis

    [Theory]
    [InlineData("MEDELLIN\nBOGOTA")]
    [InlineData("MEDELLIN\r\nBOGOTA")]
    [InlineData("MEDELLIN\n\nBOGOTA")]
    public void El_salto_de_linea_de_la_celda_parte(string texto)
    {
        foreach (var separador in new[] { "\n", "\\n", "salto de línea", "Alt+Enter" })
            Assert.Equal(["MEDELLIN", "BOGOTA"], Partir(texto, separador));
    }

    [Theory]
    [InlineData("BOGOTÁ (CUNDINAMARCA)", "BOGOTÁ", "CUNDINAMARCA")]
    [InlineData("2S2 (40HC)", "2S2", "40HC")]
    [InlineData("2S2(40HC)", "2S2", "40HC")]
    public void Lo_de_adentro_del_parentesis_es_la_segunda_parte(string texto, string fuera, string dentro)
    {
        foreach (var separador in new[] { "(", "()", "paréntesis" })
            Assert.Equal([fuera, dentro], Partir(texto, separador));
    }

    [Fact]
    public void El_parentesis_solo_da_dos_partes_y_exige_un_unico_grupo()
    {
        Assert.Null(Partir("A (B) (C)", "("));
        Assert.Null(Partir("A (B)", "(", partes: 3));
        Assert.Null(Partir("SIN PARENTESIS", "("));
        Assert.True(clsSeparadorDeTexto.Crear("(")!.SoloDosPartes);
        Assert.False(clsSeparadorDeTexto.Crear("-")!.SoloDosPartes);
    }

    // ---------------------------------------------------------------- sin inventar nada

    [Theory]
    [InlineData("MEDELLIN")]
    [InlineData("MEDELLIN - ")]
    [InlineData(" - BOGOTA")]
    [InlineData("MEDELLIN - RIONEGRO - BOGOTA")]
    [InlineData("")]
    [InlineData("   ")]
    public void Una_celda_que_no_da_exactamente_dos_partes_con_contenido_no_se_parte(string texto)
    {
        Assert.Null(Partir(texto, "-"));
    }

    [Fact]
    public void Un_texto_nulo_no_se_parte()
    {
        Assert.False(clsSeparadorDeTexto.Crear("-")!.TryPartir(null, 2, null, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("este separador es demasiado largo para ser uno")]
    public void Un_separador_vacio_o_demasiado_largo_no_se_entiende(string? separador)
    {
        Assert.Null(clsSeparadorDeTexto.Crear(separador));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("todas", true)]
    [InlineData("Primera", true)]
    [InlineData("última", true)]
    [InlineData("segunda", false)]
    public void La_aparicion_solo_admite_todas_primera_o_ultima(string? aparicion, bool valida)
    {
        Assert.Equal(valida, clsSeparadorDeTexto.EsAparicionValida(aparicion));
    }
}
