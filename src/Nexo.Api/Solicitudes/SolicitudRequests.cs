using System.ComponentModel.DataAnnotations;

namespace Nexo.Api.Solicitudes;

/// <summary>Alta de una solicitud spot (o cabecera de licitación; las líneas se cargan luego en bulk).</summary>
public class clsCrearSolicitudRequest
{
    /// <summary>Uno de los dos (ClienteId o ClienteBp) es obligatorio; lo valida el handler para devolver CLIENTE_REQUERIDO como Captura. ClienteBp resuelve o crea el espejo local del cliente del DW por NIT.</summary>
    public Guid? ClienteId { get; set; }

    public string? ClienteBp { get; set; }

    [Required]
    [RegularExpression("(?i)^(spot|licitacion)$", ErrorMessage = "Tipo debe ser 'spot' o 'licitacion'.")]
    public string Tipo { get; set; } = null!;

    public string? Modalidad { get; set; }

    public DateTimeOffset? Deadline { get; set; }

    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? ValorEstimado { get; set; }

    [Range(0, 100, ErrorMessage = "La probabilidad debe estar entre 0 y 100.")]
    public decimal? ProbabilidadCierre { get; set; }

    public clsCrearLineaRequest? Linea { get; set; }
}

public class clsCrearLineaRequest
{
    public Guid? RutaId { get; set; }
    public Guid? ConfigVehiculoId { get; set; }
    public string? Tipologia { get; set; }

    [Range(typeof(decimal), "0", "999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? Peso { get; set; }

    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? ValorMercancia { get; set; }

    /// <summary>Horas de cargue/descargue de esta línea; null usa el default de la solicitud (clsResolucionHorasLinea.Resolver).</summary>
    [Range(typeof(decimal), "0", "240", ParseLimitsInInvariantCulture = true)]
    public decimal? HorasCargue { get; set; }

    [Range(typeof(decimal), "0", "240", ParseLimitsInInvariantCulture = true)]
    public decimal? HorasDescargue { get; set; }

    /// <summary>Id de ruta que Cotifly usa para agrupar varias líneas de una misma carga heterogénea; lo pone siempre Cotifly, nunca NEXO.</summary>
    public Guid? GrupoRutaId { get; set; }

    /// <summary>Carrocería de la línea (la que devolvió <c>resolver-catalogos</c>, o el código o nombre del catálogo); se guarda aunque la línea no tenga vehículo.</summary>
    [MaxLength(100)]
    public string? Carroceria { get; set; }

    /// <summary>Id de <c>tbl_municipios</c> (el de <c>GET /ciudades</c>) de la ciudad donde se levanta el contenedor vacío. Opcional; se guarda con el nombre oficial del municipio.</summary>
    public int? CiudadLevanteMunicipioId { get; set; }

    /// <summary>Id de <c>tbl_municipios</c> de la ciudad a la que se devuelve el contenedor vacío. Opcional; marca la línea como «retorna contenedor».</summary>
    public int? CiudadDevolucionMunicipioId { get; set; }
}

/// <summary>Carga masiva de líneas de un pliego de licitación.</summary>
public class clsCargarLineasBulkRequest
{
    [Required, MinLength(1, ErrorMessage = "Debe incluir al menos una línea.")]
    public List<clsCrearLineaRequest> Lineas { get; set; } = [];
}

/// <summary>Rechazo de una solicitud por el equipo comercial, con su motivo.</summary>
public class clsRechazarSolicitudRequest
{
    [Required, MaxLength(100)]
    public string Motivo { get; set; } = null!;

    [MaxLength(500)]
    public string? Comentario { get; set; }
}
