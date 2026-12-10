namespace Nexo.Domain.Catalogos.Entidades;

/// <summary>
/// Un texto compuesto de una columna de un cliente («Turbo Hasta 4.5 ton») que la persona ya desglosó y confirmó, por cliente y por campo de NEXO al que se mapeó la columna.
/// <see cref="Valores"/> es un objeto JSON { clave: valor } con las claves de la ventana de desglose del front y todos los valores como texto, con las claves en orden alfabético
/// (así comparar el JSON sirve para saber si cambió). El próximo archivo del cliente sale desglosado sin IA.
/// </summary>
public class clsDesgloseCliente
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ClienteId { get; set; }
    public clsCliente? Cliente { get; set; }

    /// <summary>El campo de NEXO al que se mapeó la columna, en su forma canónica (<c>tipoVehiculo</c>).</summary>
    public string Campo { get; set; } = null!;

    /// <summary>El texto tal como venía en el archivo.</summary>
    public string Texto { get; set; } = null!;

    /// <summary>Sin mayúsculas, tildes ni espacios de más (la coma sí cuenta): la llave con la que se reconoce el texto.</summary>
    public string TextoNormalizado { get; set; } = null!;

    public string Valores { get; set; } = "{}";

    public Guid? CreadoPor { get; set; }
    public Guid? ActualizadoPor { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>Lo que la persona explicó sobre cómo leer los textos de una columna de un cliente; una por cliente y campo.</summary>
public class clsInstruccionesDesgloseCliente
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ClienteId { get; set; }
    public clsCliente? Cliente { get; set; }

    public string Campo { get; set; } = null!;

    public string Instrucciones { get; set; } = null!;

    public Guid? CreadoPor { get; set; }
    public Guid? ActualizadoPor { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
}
