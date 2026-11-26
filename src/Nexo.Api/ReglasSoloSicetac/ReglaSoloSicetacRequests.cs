using System.ComponentModel.DataAnnotations;

namespace Nexo.Api.ReglasSoloSicetac;

public class clsCrearReglaSoloSicetacRequest
{
    [Required, MaxLength(150)]
    public string Origen { get; set; } = null!;

    [Required, MaxLength(150)]
    public string Destino { get; set; } = null!;

    [Required, MaxLength(40)]
    public string TipoVehiculo { get; set; } = null!;
}

/// <summary>Una regla del lote: los dos extremos son códigos DANE de <c>tbl_municipios</c>. Las que no sirven no tumban el lote: se reportan como omitidas.</summary>
public class clsReglaEnLoteRequest
{
    [MaxLength(150)]
    public string? OrigenDane { get; set; }

    [MaxLength(150)]
    public string? DestinoDane { get; set; }

    [MaxLength(40)]
    public string? TipoVehiculo { get; set; }
}
