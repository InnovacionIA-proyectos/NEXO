using Nexo.Domain.Costeo.Reglas;
using Nexo.Domain.Enums;

namespace Nexo.Domain.Tests;

/// <summary>Solo la clase de viaje Extradimensionado se costea siempre a mano; la propuesta con ese motivo nunca es autocosteable, tenga o no valor.</summary>
public class clsExtradimensionadoManualDominioTests
{
    [Theory]
    [InlineData(ClaseViaje.Extradimensionado, true)]
    [InlineData(ClaseViaje.Contenedor, false)]
    [InlineData(ClaseViaje.Cupo, false)]
    [InlineData(ClaseViaje.CargaSuelta, false)]
    [InlineData(null, false)]
    public void Solo_Extradimensionado_es_siempre_manual(ClaseViaje? claseViaje, bool esperado) =>
        Assert.Equal(esperado, clsReglaDeCosteo.EsSiempreManual(claseViaje));

    [Fact]
    public void Con_el_motivo_de_Extradimensionado_la_decision_no_es_autocosteable_aunque_traiga_valor()
    {
        var conValor = new clsResultadoDeCosteo(3_300_000m, "plaza", "Valor recomendado.");

        var decision = new clsDecisionDeFlujo(conValor, ModoDecision.ConsultaCompleta, clsReglaDeCosteo.MotivoExtradimensionado);

        Assert.False(decision.Autocosteable);
        Assert.Equal("Extradimensionado: la tarifa la pone el Administrador de Tarifas.", decision.MotivoPendiente);
    }
}
