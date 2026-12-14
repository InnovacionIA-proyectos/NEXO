using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Enums;

namespace Nexo.Application.CasosDeUso.Cotizaciones;

/// <summary>
/// La fuente con que queda un flete editado. La pantalla dice de qué tarjeta de la propuesta salió el valor, pero el servidor no le cree: solo
/// conserva esa fuente si el valor es exactamente el del candidato en la propuesta actual de la línea; si no, queda Manual, sin error.
/// </summary>
public static class clsFuenteDelFleteEditado
{
    /// <summary>La etiqueta de vigencia con que la Mesa marca una histórica sugerida que ya pasó la semana.</summary>
    private const string HistoricaVencida = "vencida";

    /// <summary>La fuente que pidió la pantalla; null si no mandó ninguna. Un texto que no es una fuente es 400 <c>FUENTE_INVALIDA</c>.</summary>
    public static FuenteFlete? Pedida(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        if (!Enum.TryParse<FuenteFlete>(texto.Trim(), ignoreCase: true, out var fuente) || !Enum.IsDefined(fuente))
            throw new clsValidationFailedException("FUENTE_INVALIDA", $"Fuente de flete inválida: '{texto}'.");
        return fuente;
    }

    /// <summary>
    /// ¿El valor es el del candidato de la propuesta de esa fuente? SICE-TAC: el piso. Tarifario: la plaza, siempre que la propuesta no venga marcada como
    /// vencida. Histórica: el histórico SAP de la propuesta (las históricas sugeridas de la línea se miran aparte, con <see cref="CoincideConUnaHistoricaSugerida"/>).
    /// Manual nunca coincide con nada: es lo que queda cuando ninguna otra cosa coincide.
    /// </summary>
    public static bool CoincideConLaPropuesta(FuenteFlete fuente, decimal valor, clsPropuestaLineaDto? propuesta) => fuente switch
    {
        FuenteFlete.Sicetac => propuesta?.Sicetac?.Valor == valor,
        FuenteFlete.Tarifario => propuesta is { Vencida: false } && propuesta.Plaza?.Valor == valor,
        FuenteFlete.Historica => propuesta?.HistoricoSap?.Valor == valor,
        _ => false,
    };

    /// <summary>¿Alguna histórica sugerida de la línea que no esté vencida vale exactamente <paramref name="valor"/>?</summary>
    public static bool CoincideConUnaHistoricaSugerida(decimal valor, IReadOnlyList<clsHistoricaSugeridaDto>? sugeridas) =>
        sugeridas?.Any(h => h.Valor == valor && h.Vigencia != HistoricaVencida) == true;
}
