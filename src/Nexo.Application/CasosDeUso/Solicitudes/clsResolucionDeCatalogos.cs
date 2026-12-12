using System.Globalization;
using System.Text;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>Resuelve ruta y configuración de vehículo desde texto libre contra el catálogo, creando lo que falte; es la normalización única para no duplicar rutas ni vehículos según la entrada.</summary>
public static class clsResolucionDeCatalogos
{
    public static string? Limpiar(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var colapsado = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return System.Text.RegularExpressions.Regex.Replace(colapsado, @"\s+([.,])", "$1");
    }

    /// <summary>
    /// Clave de comparación (no lo que se guarda: eso sale de <see cref="Limpiar"/>): sin tildes y con <c>_</c> y <c>-</c> unificados a espacio, para que
    /// "Bogotá"/"Bogota" o "Furgon Refrigerado"/"FURGON_REFRIGERADO" resuelvan a la MISMA fila; si dos filas viejas colapsan gana la primera.
    /// Otras formas ("T.MULA" vs "Tractomula") NO se unifican a propósito: esa equivalencia la decide un humano en la cuarentena.
    /// </summary>
    public static string Normalizar(string? s)
    {
        var limpio = Limpiar(s);
        if (limpio is null) return string.Empty;
        var sinSeparadores = limpio.Replace('_', ' ').Replace('-', ' ');
        return (Limpiar(SinTildes(sinSeparadores)) ?? string.Empty).ToUpperInvariant();
    }

    public static string ClaveRuta(string origen, string destino) => $"{Normalizar(origen)}|{Normalizar(destino)}";

    public static string ClaveVehiculo(string tipo, string? carroceria) => $"{Normalizar(tipo)}|{Normalizar(carroceria)}";

    /// <summary>
    /// Indexa las configuraciones de vehículo por clave normalizada. Si varias comparten clave ("Furgón" y "FURGON") gana una oficial no
    /// descartada y, entre iguales, la más antigua, para que el resultado no dependa del orden de la base.
    /// </summary>
    public static Dictionary<string, clsConfiguracionVehiculo> IndexarVehiculosPorClave(IEnumerable<clsConfiguracionVehiculo> vehiculos) =>
        vehiculos.GroupBy(v => ClaveVehiculo(v.TipoVehiculo, v.Carroceria))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.EsCatalogoOficial && !v.Descartada).ThenBy(v => v.CreatedAt).First());

    public static string SinTildes(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Indexa las rutas por clave normalizada. Si varias comparten clave ("Bogotá" y "BOGOTA") gana la que tiene más municipios y, entre iguales,
    /// la más antigua, para que el resultado no dependa del orden en que vienen de la base.
    /// </summary>
    public static Dictionary<string, clsRuta> IndexarRutasPorClave(IEnumerable<clsRuta> rutas) =>
        rutas.GroupBy(r => ClaveRuta(r.Origen, r.Destino))
            .ToDictionary(g => g.Key, g => g
                .OrderByDescending(r => (r.OrigenMunicipioId is null ? 0 : 1) + (r.DestinoMunicipioId is null ? 0 : 1))
                .ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).First());

    /// <summary>
    /// Busca la ruta en el diccionario cargado o la crea. Con los ids de municipio que el frontend resolvió con el buscador de ciudades se busca
    /// primero por municipios (en todas las rutas) y después por texto; por texto solo sirve una ruta que no tenga OTRO municipio en ninguno de los
    /// dos extremos, y a esa solo se le completan los ids vacíos, nunca se cambian los que ya tiene (un mismo nombre existe en varios departamentos).
    /// Si el texto ya es de una ruta con otro municipio se crea una ruta nueva, y como Origen/Destino son únicos el extremo que choca lleva el
    /// departamento («RIONEGRO (SANTANDER)») y, si ese nombre también existe, el código DANE («RIONEGRO (SANTANDER 68615000)»). Una ruta nueva
    /// con id toma su nombre del municipio del catálogo (<paramref name="municipios"/>, por id). Sin ids todo sigue por texto.
    /// </summary>
    public static (clsRuta clsRuta, bool Creada) ResolverRuta(
        string origen, string destino, IDictionary<string, clsRuta> rutasPorClave, IRutasCatalogoPort catalogo,
        int? origenMunicipioId = null, int? destinoMunicipioId = null, IReadOnlyDictionary<int, clsMunicipio>? municipios = null)
    {
        var nombreOrigen = NombreDelMunicipio(origenMunicipioId, municipios) ?? Limpiar(origen)!;
        var nombreDestino = NombreDelMunicipio(destinoMunicipioId, municipios) ?? Limpiar(destino)!;
        var clave = ClaveRuta(origen, destino);

        if (origenMunicipioId is not null && destinoMunicipioId is not null)
        {
            // Pueden existir varias rutas con los mismos municipios: gana la que coincide por texto y, si ninguna, la más antigua.
            var porMunicipios = rutasPorClave.Values.Distinct()
                .Where(r => r.OrigenMunicipioId == origenMunicipioId && r.DestinoMunicipioId == destinoMunicipioId)
                .OrderByDescending(r => ClaveRuta(r.Origen, r.Destino) == clave || ClaveRuta(r.Origen, r.Destino) == ClaveRuta(nombreOrigen, nombreDestino))
                .ThenBy(r => r.CreatedAt).ThenBy(r => r.Id)
                .FirstOrDefault();
            if (porMunicipios is not null) return (porMunicipios, false);
        }

        // Por texto, con el texto escrito o con el nombre oficial; la que sirve es la primera sin otro municipio en un extremo.
        foreach (var claveTexto in new[] { clave, ClaveRuta(nombreOrigen, nombreDestino) }.Distinct())
        {
            if (rutasPorClave.TryGetValue(claveTexto, out var ruta) && Compatible(ruta, origenMunicipioId, destinoMunicipioId))
                return (Completar(ruta, origenMunicipioId, destinoMunicipioId), false);
        }

        // El texto es de una ruta con otro municipio (o no hay ruta): se crea una nueva y el extremo que choca lleva el departamento.
        var chocaOrigen = ExtremoOcupado(rutasPorClave, clave, nombreOrigen, nombreDestino, r => r.OrigenMunicipioId, origenMunicipioId);
        var chocaDestino = ExtremoOcupado(rutasPorClave, clave, nombreOrigen, nombreDestino, r => r.DestinoMunicipioId, destinoMunicipioId);
        // Primero con los nombres oficiales tal cual; si ese par ya es de otra ruta, con el departamento y, si también, con el departamento y el DANE.
        foreach (var variante in new[] { Variante.Nombre, Variante.Departamento, Variante.DepartamentoYDane })
        {
            var o = chocaOrigen ? NombreConDepartamento(nombreOrigen, origenMunicipioId, municipios, variante) : nombreOrigen;
            var d = chocaDestino ? NombreConDepartamento(nombreDestino, destinoMunicipioId, municipios, variante) : nombreDestino;
            if (!rutasPorClave.TryGetValue(ClaveRuta(o, d), out var existente))
                return (Crear(o, d, origenMunicipioId, destinoMunicipioId, clave, rutasPorClave, catalogo), true);
            if (Compatible(existente, origenMunicipioId, destinoMunicipioId))
                return (Completar(existente, origenMunicipioId, destinoMunicipioId), false);
        }

        return (Crear(nombreOrigen, nombreDestino, origenMunicipioId, destinoMunicipioId, clave, rutasPorClave, catalogo), true);
    }

    /// <summary>La ruta sirve para la línea si, en cada extremo con id, no tiene otro municipio.</summary>
    private static bool Compatible(clsRuta ruta, int? origenMunicipioId, int? destinoMunicipioId) =>
        (origenMunicipioId is null || ruta.OrigenMunicipioId is null || ruta.OrigenMunicipioId == origenMunicipioId)
        && (destinoMunicipioId is null || ruta.DestinoMunicipioId is null || ruta.DestinoMunicipioId == destinoMunicipioId);

    private static clsRuta Completar(clsRuta ruta, int? origenMunicipioId, int? destinoMunicipioId)
    {
        ruta.OrigenMunicipioId ??= origenMunicipioId;
        ruta.DestinoMunicipioId ??= destinoMunicipioId;
        return ruta;
    }

    /// <summary>true si la ruta que ya tiene ese texto es de otro municipio en este extremo.</summary>
    private static bool ExtremoOcupado(
        IDictionary<string, clsRuta> rutasPorClave, string clave, string nombreOrigen, string nombreDestino,
        Func<clsRuta, int?> extremo, int? municipioId) =>
        municipioId is { } id && new[] { clave, ClaveRuta(nombreOrigen, nombreDestino) }.Distinct()
            .Any(k => rutasPorClave.TryGetValue(k, out var r) && extremo(r) is { } otro && otro != id);

    private enum Variante { Nombre, Departamento, DepartamentoYDane }

    private static string NombreConDepartamento(string nombre, int? municipioId, IReadOnlyDictionary<int, clsMunicipio>? municipios, Variante variante)
    {
        if (variante == Variante.Nombre || municipioId is not { } id) return nombre;
        if (municipios is null || !municipios.TryGetValue(id, out var m)) return $"{nombre} ({(variante == Variante.DepartamentoYDane ? "ID " : "")}{id})";
        var departamento = Limpiar(m.Departamento)?.ToUpperInvariant();
        return variante == Variante.DepartamentoYDane ? $"{nombre} ({departamento} {m.CodigoDane})" : $"{nombre} ({departamento})";
    }

    private static clsRuta Crear(
        string origen, string destino, int? origenMunicipioId, int? destinoMunicipioId, string claveTexto,
        IDictionary<string, clsRuta> rutasPorClave, IRutasCatalogoPort catalogo)
    {
        var ruta = new clsRuta { Origen = origen, Destino = destino, OrigenMunicipioId = origenMunicipioId, DestinoMunicipioId = destinoMunicipioId };
        catalogo.Agregar(ruta);
        // La clave del texto escrito solo se ocupa si estaba libre: si es de otra ruta (otro municipio) debe seguir siendo suya.
        rutasPorClave.TryAdd(claveTexto, ruta);
        rutasPorClave[ClaveRuta(origen, destino)] = ruta;
        return ruta;
    }

    private static string? NombreDelMunicipio(int? id, IReadOnlyDictionary<int, clsMunicipio>? municipios) =>
        id is { } i && municipios is not null && municipios.TryGetValue(i, out var m) ? Limpiar(m.Municipio) : null;

    /// <summary>
    /// Los municipios de los ids que traen las líneas, por id; null si ninguna trae ids. 400 <c>MUNICIPIO_NO_ENCONTRADO</c> si algún id no
    /// está en el catálogo.
    /// </summary>
    public static Task<IReadOnlyDictionary<int, clsMunicipio>?> CargarMunicipiosAsync(
        IMunicipiosRepository repositorio, IEnumerable<(int Linea, int? OrigenId, int? DestinoId)> lineas, CancellationToken ct) =>
        CargarMunicipiosAsync(repositorio, lineas, [], ct);

    /// <summary>Igual, y además valida los ids de la ciudad de levante y la de devolución del contenedor.</summary>
    public static async Task<IReadOnlyDictionary<int, clsMunicipio>?> CargarMunicipiosAsync(
        IMunicipiosRepository repositorio, IEnumerable<(int Linea, int? OrigenId, int? DestinoId)> lineas,
        IEnumerable<(int Linea, int? LevanteId, int? DevolucionId)> ciudadesDeContenedor, CancellationToken ct)
    {
        var pedidas = lineas.ToList();
        var deContenedor = ciudadesDeContenedor.ToList();
        if (pedidas.All(l => l.OrigenId is null && l.DestinoId is null) && deContenedor.All(l => l.LevanteId is null && l.DevolucionId is null)) return null;

        var catalogo = (await repositorio.ListarAsync(ct)).ToDictionary(m => m.Id);
        foreach (var (linea, origenId, destinoId) in pedidas)
        {
            ValidarId(catalogo, linea, "origen", origenId);
            ValidarId(catalogo, linea, "destino", destinoId);
        }
        foreach (var (linea, levanteId, devolucionId) in deContenedor)
        {
            ValidarId(catalogo, linea, "levante", levanteId);
            ValidarId(catalogo, linea, "devolución", devolucionId);
        }
        return catalogo;
    }

    private static void ValidarId(Dictionary<int, clsMunicipio> catalogo, int linea, string cual, int? id)
    {
        if (id is { } i && !catalogo.ContainsKey(i))
            throw new Common.Exceptions.clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", $"Línea {linea}: el municipio de {cual} {i} no existe en el catálogo.");
    }

    /// <summary>
    /// Igual que <see cref="ResolverRuta"/> para el vehículo (opcional). Una fila nueva nace SIEMPRE en cuarentena (EsCatalogoOficial = false):
    /// la equivalencia con un código canónico del Cubicador la decide un humano. Antes se consulta <paramref name="aliasVehiculo"/>
    /// (<c>AliasNormalizado → código</c>): si el texto es un alias ("TB", "Turbo" → 2L2) se usa el CÓDIGO, la fila nace oficial y una fila en
    /// cuarentena con ese código y carrocería se promueve (no si alguien la descartó). La carrocería no se toca.
    /// Un tipo que es un código de la tabla de traducción (<paramref name="oficialidad"/>) cuenta igual que un alias, pero solo con la carrocería
    /// vacía o del catálogo: con otra, la configuración nace en cuarentena como un texto libre.
    /// </summary>
    public static (clsConfiguracionVehiculo? Vehiculo, bool Creado) ResolverVehiculo(
        string? tipoVehiculo, string? carroceria,
        IDictionary<string, clsConfiguracionVehiculo> vehiculosPorClave, IConfiguracionesVehiculoPort catalogo,
        IReadOnlyDictionary<string, string>? aliasVehiculo = null, Catalogos.clsOficialidadDeVehiculos? oficialidad = null)
    {
        if (string.IsNullOrWhiteSpace(tipoVehiculo)) return (null, false);

        string? codigoAlias = null;
        if (aliasVehiculo is not null && aliasVehiculo.TryGetValue(Normalizar(tipoVehiculo), out var codigo)) codigoAlias = codigo;
        codigoAlias ??= oficialidad?.CodigoOficial(tipoVehiculo, carroceria);
        var tipo = codigoAlias ?? tipoVehiculo;

        var clave = ClaveVehiculo(tipo, carroceria);
        if (vehiculosPorClave.TryGetValue(clave, out var vehiculo))
        {
            if (codigoAlias is not null && !vehiculo.EsCatalogoOficial && !vehiculo.Descartada) vehiculo.EsCatalogoOficial = true;
            return (vehiculo, false);
        }

        vehiculo = new clsConfiguracionVehiculo
        {
            TipoVehiculo = Limpiar(tipo)!, Carroceria = Limpiar(carroceria), EsCatalogoOficial = codigoAlias is not null,
        };
        catalogo.Agregar(vehiculo);
        vehiculosPorClave[clave] = vehiculo;
        return (vehiculo, true);
    }

    /// <summary>Las clases de contenedor de SAP (tblSAPClaseContenedor) que la captura reconoce dentro de un texto libre.</summary>
    private static readonly string[] ClasesContenedor = ["CNT20.IT", "CNT20.RE", "CNT20.ST", "CNT40.HC", "CNT40.RE"];

    /// <summary>
    /// Código de la clase de contenedor del texto, en este orden: alias (<paramref name="aliasContenedor"/>: "40 HC" → CNT40.HC), código SAP
    /// dentro del texto ("cnt 40 hc") y el texto tal cual (máx. 20). Null si no vino nada.
    /// </summary>
    public static string? ResolverClaseContenedor(string? valor, IReadOnlyDictionary<string, string>? aliasContenedor = null)
    {
        var limpio = Limpiar(valor);
        if (limpio is null) return null;

        if (aliasContenedor is not null && aliasContenedor.TryGetValue(Normalizar(limpio), out var codigo)) return codigo;

        var n = limpio.ToUpperInvariant().Replace(" ", "").Replace(".", "").Replace("-", "").Replace("_", "");
        foreach (var c in ClasesContenedor)
            if (n.Contains(c.Replace(".", ""))) return c;
        return limpio.Length <= 20 ? limpio : limpio[..20];
    }

    /// <summary>Los códigos de clase de contenedor de SAP — el diccionario de alias también los acepta aunque aún no tengan ningún alias.</summary>
    public static IReadOnlyList<string> CodigosClaseContenedor => ClasesContenedor;
}
