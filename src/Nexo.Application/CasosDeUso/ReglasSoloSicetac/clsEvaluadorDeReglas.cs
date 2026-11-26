using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.ReglasSoloSicetac;

/// <summary>
/// Decide si una fila (origen, destino, tipo de vehículo) puede crearse como regla Solo SICE-TAC. Origen y destino tienen que ser un código DANE de
/// <c>tbl_municipios</c>: un texto como «Cartagena» crearía una regla que nunca aplica a ninguna línea, porque las reglas se comparan por código DANE.
/// </summary>
internal sealed class clsEvaluadorDeReglas(IReadOnlySet<string> codigosDane, ISet<string> clavesExistentes, IReadOnlySet<string> codigosVehiculo)
{
    internal enum Resultado { Valida, Incompleta, Duplicada, OrigenInvalido, DestinoInvalido, VehiculoInvalido }

    /// <summary>
    /// Con los ceros iniciales que Excel pierde en un número («5001000» por «05001000»; la matriz SICE-TAC también los muestra así) se completa a los 8
    /// dígitos del catálogo. Cualquier otro valor queda como texto normalizado.
    /// </summary>
    internal static string NormalizarDane(string? valor)
    {
        var limpio = clsTexto.Normalizar(valor);
        return limpio.Length is > 0 and < 8 && limpio.All(char.IsDigit) ? limpio.PadLeft(8, '0') : limpio;
    }

    /// <summary>Con <see cref="Resultado.Valida"/> deja la clave registrada: dos filas iguales del mismo envío son una creada y una duplicada.</summary>
    public (Resultado Resultado, string Origen, string Destino, string Vehiculo) Evaluar(string? origen, string? destino, string? vehiculo)
    {
        var o = NormalizarDane(origen);
        var d = NormalizarDane(destino);
        var v = clsTexto.Normalizar(vehiculo);
        if (o.Length == 0 || d.Length == 0 || v.Length == 0) return (Resultado.Incompleta, o, d, v);

        // El duplicado se mira ANTES que el catálogo: una regla ya guardada no puede ser «inválida» (hay códigos que SAP no trae, como 3S2 y 2L3).
        var clave = $"{o}|{d}|{v}";
        if (clavesExistentes.Contains(clave)) return (Resultado.Duplicada, o, d, v);
        if (!codigosDane.Contains(o)) return (Resultado.OrigenInvalido, o, d, v);
        if (!codigosDane.Contains(d)) return (Resultado.DestinoInvalido, o, d, v);
        if (!codigosVehiculo.Contains(v)) return (Resultado.VehiculoInvalido, o, d, v);

        clavesExistentes.Add(clave);
        return (Resultado.Valida, o, d, v);
    }
}
