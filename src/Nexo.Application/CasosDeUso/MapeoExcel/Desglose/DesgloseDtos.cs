namespace Nexo.Application.CasosDeUso.MapeoExcel.Desglose;

/// <summary>Los valores que vienen del front: una opción de vehículo (<c>codigo</c> y su descripción).</summary>
public sealed record clsVehiculoOpcionInput(string? Codigo, string? Descripcion);

/// <summary>
/// Las listas de NEXO que el front manda para que la IA escoja de ahí. Cada lista se limpia sin error (nunca da 400): sin vacíos, repetidos ni textos de más de 150 caracteres, máximo 200.
/// Una lista vacía (o sin enviar) significa que ese campo siempre sale en null.
/// </summary>
public sealed record clsOpcionesDesgloseInput(
    IReadOnlyList<string?>? LineasNegocio, IReadOnlyList<string?>? ClasesViaje, IReadOnlyList<string?>? ClasesContenedor,
    IReadOnlyList<clsVehiculoOpcionInput?>? Vehiculos, IReadOnlyList<string?>? Carrocerias);

/// <summary>El desglose de un texto. null = «la IA no lo llenó», no «no».</summary>
/// <param name="Texto">El texto tal como llegó, sin espacios en los extremos.</param>
/// <param name="Origen"><c>guardado</c> (lo confirmó una persona antes), <c>ia</c> o <c>sin-ia</c> (sin desglose: IA apagada, no respondió, tope, o no devolvió el texto).</param>
/// <param name="ValorMercancia">La IA no lo llena: solo un texto guardado lo puede traer.</param>
public sealed record clsValorDesglosadoDto(
    string Texto, string? LineaNegocio, string? ClaseViaje, string? ClaseContenedor, string? TipoVehiculo, string? Carroceria,
    decimal? PesoKg, string? CiudadDevolucion, bool? RetornaContenedor, bool? LevanteContenedorDiferente, bool? Exclusivo, bool? Consolidado,
    double Confianza, string? Nota, string Origen, decimal? ValorMercancia);

public sealed record clsResultadoDesgloseDto(
    bool IaUsada, string? MotivoSinIa, string? Resumen, IReadOnlyList<string> Dudas,
    IReadOnlyList<clsValorDesglosadoDto> Valores, IReadOnlyList<string> Avisos);

/// <summary>Un desglose confirmado para un texto: <paramref name="Valores"/> son las claves de la ventana de desglose con sus valores como texto.</summary>
public sealed record clsDesgloseGuardadoDto(string Texto, IReadOnlyDictionary<string, string> Valores, DateTimeOffset ActualizadoEn);

public sealed record clsDesglosesClienteDto(string? Instrucciones, IReadOnlyList<clsDesgloseGuardadoDto> Desgloses);

public sealed record clsGuardarDesglosesResultDto(int Creados, int Actualizados, int Borrados, string? Instrucciones);
