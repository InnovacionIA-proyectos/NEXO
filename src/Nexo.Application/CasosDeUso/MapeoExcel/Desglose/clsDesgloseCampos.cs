using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.MapeoExcel.Desglose;

/// <summary>Los orígenes de cada entrada de <c>desglosar-valores</c>.</summary>
public static class clsOrigenesDesglose
{
    public const string Guardado = "guardado";
    public const string Ia = "ia";
    public const string SinIa = "sin-ia";
}

/// <summary>El <c>campo</c> de NEXO al que se mapeó la columna cuyos textos se desglosan: uno de los campos destino del diccionario, menos <c>ignorar</c>.</summary>
public static class clsDesgloseCampos
{
    public const int MaxCaracteresCampo = 50;

    private static readonly IReadOnlyList<string> Validos = clsTerminoCliente.CamposDestino.Where(c => c != "ignorar").ToList();

    /// <summary>La forma canónica del campo (<c>TIPOVEHICULO</c> → <c>tipoVehiculo</c>), sin importar mayúsculas; null si no es uno válido.</summary>
    public static string? Canonico(string? campo) => clsTerminoCliente.Canonico(Validos, campo);

    /// <summary>Valida y devuelve el campo en su forma canónica: vacío → <c>CAMPO_REQUERIDO</c>; otro → <c>CAMPO_INVALIDO</c>.</summary>
    public static string Exigir(string? campo)
    {
        if (string.IsNullOrWhiteSpace(campo))
            throw new clsValidationFailedException("CAMPO_REQUERIDO", "Indica el campo de NEXO al que se mapeó la columna.");
        return Canonico(campo)
            ?? throw new clsValidationFailedException("CAMPO_INVALIDO",
                $"'{campo.Trim()}' no es un campo de NEXO. Valores válidos: {string.Join(", ", Validos)}.");
    }
}
