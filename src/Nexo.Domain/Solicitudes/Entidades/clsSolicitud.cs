using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Usuarios.Entidades;

namespace Nexo.Domain.Solicitudes.Entidades;

/// <summary>Cabecera de una solicitud de cotización (spot o licitación).</summary>
public class clsSolicitud : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    public Guid ClienteId { get; set; }

    [JsonIgnore]
    public clsCliente? clsCliente { get; set; }

    [Required]
    public TipoSolicitud Tipo { get; set; }

    public ModalidadSolicitud? Modalidad { get; set; }

    /// <summary>Condiciones del servicio (recogida/entrega, ratas cargue/descargue, seguridad, póliza) como JSON.</summary>
    public string? CondicionesServicio { get; set; }

    /// <summary>Fecha límite de respuesta (SLA). Insumo de la urgencia del score.</summary>
    public DateTimeOffset? Deadline { get; set; }

    /// <summary>Probabilidad de cierre (0–1 o 0–100). Insumo del score.</summary>
    [Range(0, 100)]
    public decimal? ProbabilidadCierre { get; set; }

    /// <summary>Valor económico estimado en COP. Insumo del score.</summary>
    [Range(typeof(decimal), "0", "9999999999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? ValorEstimado { get; set; }

    /// <summary>Score de prioridad calculado y persistido (0–100). Solo lectura para el API.</summary>
    [Range(0, 100)]
    public decimal ScorePrioridad { get; set; }

    public EstadoSolicitud Estado { get; set; } = EstadoSolicitud.Pendiente;

    /// <summary>Última vez que la solicitud quedó <see cref="EstadoSolicitud.Autocosteada"/>; el Tablero la compara con la fecha límite para el cumplimiento a tiempo.</summary>
    public DateTimeOffset? AutocosteadaAt { get; set; }

    [Required]
    public Guid CreadoPor { get; set; }

    /// <summary>Nombre del comercial que pidió la solicitud, tal como estaba al crearla: lo envía Cotifly o, si no viene, el del usuario autenticado.</summary>
    [MaxLength(200)]
    public string? NombreComercial { get; set; }

    [JsonIgnore]
    public clsUsuario? Creador { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Token de concurrencia optimista (rowversion).</summary>
    public byte[]? RowVersion { get; set; }

    [JsonIgnore]
    public ICollection<clsLineaSolicitud> Lineas { get; set; } = new List<clsLineaSolicitud>();

    [JsonIgnore]
    public ICollection<clsCotizacion> Cotizaciones { get; set; } = new List<clsCotizacion>();
}
