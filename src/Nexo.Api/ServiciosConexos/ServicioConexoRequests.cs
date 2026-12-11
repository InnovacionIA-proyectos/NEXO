using System.ComponentModel.DataAnnotations;

namespace Nexo.Api.ServiciosConexos;

/// <summary>Origen/Destino/Puerto/Ruta/TipoMaquina son opcionales: cada tipo de servicio usa solo los que le corresponden y los demás se normalizan a "NO APLICA".</summary>
public class clsCrearServicioConexoRequest
{
    [Required, MaxLength(30)]
    public string CodigoServicio { get; set; } = null!;

    [Required, MaxLength(120)]
    public string TipoServicio { get; set; } = null!;

    [MaxLength(150)]
    public string? Origen { get; set; }

    [MaxLength(150)]
    public string? Destino { get; set; }

    [MaxLength(50)]
    public string? Puerto { get; set; }

    [MaxLength(50)]
    public string? Ruta { get; set; }

    [MaxLength(60)]
    public string? TipoMaquina { get; set; }

    [Required, Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal CostoUnitario { get; set; }

    /// <summary>Precio al cliente del servicio, con su margen incluido. Opcional: sin él, el servicio se cotiza a su costo.</summary>
    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? PrecioVenta { get; set; }

    [Required, MaxLength(30)]
    public string Unidad { get; set; } = null!;

    [Required]
    public DateOnly Vigencia { get; set; }

    /// <summary>Segmento del catálogo: "logistico" o "adicional". Por defecto "logistico".</summary>
    [MaxLength(20)]
    public string? Categoria { get; set; }

    public bool Activo { get; set; } = true;

    /// <summary>Id de <c>tbl_municipios</c> del origen. Obligatorio en Almacenamiento, ITR y Acompañamiento; el precinto no lleva.</summary>
    public int? OrigenMunicipioId { get; set; }

    /// <summary>Id de <c>tbl_municipios</c> del destino. Obligatorio en Acompañamiento.</summary>
    public int? DestinoMunicipioId { get; set; }

    /// <summary>Zonas SAP (<c>ZTC_...</c>) que cubre el servicio de región en el origen. En cada extremo va un municipio o zonas, no los dos.</summary>
    public List<string>? OrigenZonas { get; set; }

    /// <summary>Zonas SAP que cubre el servicio de región en el destino.</summary>
    public List<string>? DestinoZonas { get; set; }
}

/// <summary>PATCH: solo se actualizan los campos presentes (no nulos).</summary>
public class clsEditarServicioConexoRequest
{
    [MaxLength(30)]
    public string? CodigoServicio { get; set; }

    [MaxLength(120)]
    public string? TipoServicio { get; set; }

    [MaxLength(150)]
    public string? Origen { get; set; }

    [MaxLength(150)]
    public string? Destino { get; set; }

    [MaxLength(50)]
    public string? Puerto { get; set; }

    [MaxLength(50)]
    public string? Ruta { get; set; }

    [MaxLength(60)]
    public string? TipoMaquina { get; set; }

    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? CostoUnitario { get; set; }

    /// <summary>Nuevo precio de venta. Un PATCH sin este campo no lo toca; para borrarlo usa <see cref="LimpiarPrecioVenta"/>.</summary>
    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? PrecioVenta { get; set; }

    /// <summary><c>true</c> deja el servicio sin precio de venta (se cotizará a su costo). No se puede combinar con <see cref="PrecioVenta"/>.</summary>
    public bool? LimpiarPrecioVenta { get; set; }

    [MaxLength(30)]
    public string? Unidad { get; set; }

    public DateOnly? Vigencia { get; set; }

    [MaxLength(20)]
    public string? Categoria { get; set; }

    public bool? Activo { get; set; }

    /// <summary>Nuevo municipio de origen (id de <c>tbl_municipios</c>). Sin este campo no se toca.</summary>
    public int? OrigenMunicipioId { get; set; }

    /// <summary>Nuevo municipio de destino (id de <c>tbl_municipios</c>). Sin este campo no se toca.</summary>
    public int? DestinoMunicipioId { get; set; }

    /// <summary>Zonas SAP del origen: ausente no las toca; una lista (aunque vaya vacía) reemplaza las que había.</summary>
    public List<string>? OrigenZonas { get; set; }

    /// <summary>Zonas SAP del destino: ausente no las toca; una lista reemplaza las que había.</summary>
    public List<string>? DestinoZonas { get; set; }
}

/// <summary>Una fila de <c>POST api/servicios-conexos/lote</c>. Lo que falta o es inválido se reporta como omitida de esa fila, no como un 400 de todo el lote.</summary>
public class clsServicioEnLoteRequest
{
    [MaxLength(30)]
    public string? CodigoServicio { get; set; }

    [MaxLength(120)]
    public string? TipoServicio { get; set; }

    [MaxLength(150)]
    public string? Origen { get; set; }

    [MaxLength(150)]
    public string? Destino { get; set; }

    [MaxLength(50)]
    public string? Puerto { get; set; }

    [MaxLength(50)]
    public string? Ruta { get; set; }

    [MaxLength(60)]
    public string? TipoMaquina { get; set; }

    public decimal? CostoUnitario { get; set; }

    public decimal? PrecioVenta { get; set; }

    [MaxLength(30)]
    public string? Unidad { get; set; }

    public DateOnly? Vigencia { get; set; }

    [MaxLength(20)]
    public string? Categoria { get; set; }

    public bool? Activo { get; set; }

    public int? OrigenMunicipioId { get; set; }

    public int? DestinoMunicipioId { get; set; }

    public List<string>? OrigenZonas { get; set; }

    public List<string>? DestinoZonas { get; set; }
}
