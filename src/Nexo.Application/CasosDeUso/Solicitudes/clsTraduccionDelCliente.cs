using Nexo.Application.CasosDeUso.Catalogos;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
using Nexo.Application.CasosDeUso.MapeoExcel;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>
/// Lo que el diccionario del cliente dice del vehículo y de la carrocería. Es la única pieza que traduce esos dos textos con el diccionario del cliente,
/// y la usan la vista previa de la importación y todos los caminos que guardan, para que el orden sea el mismo en todos:
/// diccionario del cliente → alias generales → catálogo oficial.
/// </summary>
/// <param name="valores"><c>(campo, término normalizado) → valor de NEXO</c>, tal como lo devuelve <see cref="clsValoresDelCliente.CargarAsync"/>.</param>
public sealed class clsTraduccionDelCliente(IReadOnlyDictionary<(string Campo, string Termino), string> valores)
{
    public const string ContextoVehiculo = "tipoVehiculo";
    public const string ContextoCarroceria = "carroceria";

    /// <summary>Sin diccionario: no traduce nada.</summary>
    public static readonly clsTraduccionDelCliente Vacia = new(new Dictionary<(string Campo, string Termino), string>());

    /// <summary>Los valores del diccionario del cliente (y los generales); sin cliente solo valen los generales.</summary>
    public static async Task<clsTraduccionDelCliente> CargarAsync(
        IDiccionarioClienteRepository diccionario, Guid? clienteId, CancellationToken ct) =>
        new(await clsValoresDelCliente.CargarAsync(diccionario, clienteId, ct));

    /// <summary>
    /// El código de vehículo al que el diccionario traduce el texto normalizado. Null si no tiene ese término o si apunta a un código que no
    /// está activo en la tabla de traducción de vehículos: ese término no se usa y la resolución sigue con los alias y el catálogo.
    /// </summary>
    public string? Vehiculo(string normalizado, clsOficialidadDeVehiculos oficialidad) =>
        valores.TryGetValue((ContextoVehiculo, normalizado), out var concepto) ? oficialidad.CodigoDeLaTabla(concepto) : null;

    /// <summary>
    /// Los alias generales de vehículo con los términos válidos del diccionario del cliente por encima: ante el mismo texto gana el del cliente.
    /// Se entrega a <see cref="clsResolucionDeCatalogos.ResolverVehiculo"/> en lugar del mapa de alias solo.
    /// </summary>
    public IReadOnlyDictionary<string, string> AliasDeVehiculo(IReadOnlyDictionary<string, string> aliasGenerales, clsOficialidadDeVehiculos oficialidad)
    {
        var resultado = new Dictionary<string, string>(aliasGenerales);
        foreach (var ((campo, termino), _) in valores)
            if (campo == ContextoVehiculo && Vehiculo(termino, oficialidad) is { } codigo)
                resultado[termino] = codigo;
        return resultado;
    }

    /// <summary>El valor de carrocería con el que el diccionario traduce el texto normalizado; null si no lo tiene.</summary>
    public string? Carroceria(string normalizado) =>
        valores.TryGetValue((ContextoCarroceria, normalizado), out var valor) ? valor : null;

    /// <summary>La carrocería de una línea antes de resolverla contra el catálogo: la del diccionario si la tiene y, si no, el texto recibido.</summary>
    public string? CarroceriaDeLinea(string? texto) =>
        Carroceria(clsResolucionDeCatalogos.Normalizar(texto)) ?? texto;
}
