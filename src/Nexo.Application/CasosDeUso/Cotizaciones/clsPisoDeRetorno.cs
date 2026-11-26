using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.Cotizaciones;

/// <summary>El valor del retorno del contenedor tiene su propio piso SICE-TAC (el del viaje vacío), aparte del piso del flete.</summary>
public static class clsPisoDeRetorno
{
    /// <summary>
    /// Con piso: un retorno menor se rechaza; al agregar, en una línea que retorna contenedor, un retorno vacío o en 0 también; al editar, vacío es «no se toca».
    /// Sin piso en una línea que retorna contenedor el retorno no se puede verificar: al editar un valor se pide <paramref name="confirmarSinPiso"/>; al agregar se guarda.
    /// </summary>
    public static void Validar(bool retornaContenedor, decimal? piso, decimal? valor, bool esEdicion, bool confirmarSinPiso)
    {
        if (piso is { } minimo)
        {
            var aValidar = valor ?? (esEdicion || !retornaContenedor ? null : 0m);
            if (aValidar is { } v && v < minimo)
                throw new clsValidationFailedException("RETORNO_BAJO_PISO_SICETAC",
                    $"El retorno ({clsMoneda.Pesos(v)}) está por debajo del piso SICE-TAC del viaje vacío ({clsMoneda.Pesos(minimo)}). No se puede guardar un valor por debajo del piso.");
            return;
        }

        if (retornaContenedor && esEdicion && valor is not null && !confirmarSinPiso)
            throw new clsConflictException("PISO_RETORNO_NO_VERIFICABLE",
                $"No se pudo verificar el piso SICE-TAC del retorno del contenedor. El retorno ({clsMoneda.Pesos(valor.Value)}) no se guardó: " +
                "confirme (confirmarSinPiso = true) si quiere guardarlo sin verificar el piso.");
    }
}
