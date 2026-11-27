using Nexo.Application.Common.Exceptions;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>El nombre del comercial que se guarda con la solicitud: el que envía el cliente de la API y, si no viene, el del usuario autenticado.</summary>
public static class clsNombreComercial
{
    public const int MaxCaracteres = 200;

    /// <summary>El nombre ya limpio, o null si no vino (vacío o solo espacios). Más de <see cref="MaxCaracteres"/> es 400.</summary>
    public static string? Limpiar(string? nombre)
    {
        var limpio = nombre?.Trim();
        if (string.IsNullOrEmpty(limpio)) return null;
        if (limpio.Length > MaxCaracteres)
            throw new clsValidationFailedException("NOMBRE_COMERCIAL_DEMASIADO_LARGO", $"El nombre del comercial admite máximo {MaxCaracteres} caracteres.");
        return limpio;
    }

    public static string? Resolver(string? enviado, string? delUsuario)
    {
        var propio = Limpiar(enviado);
        if (propio is not null) return propio;
        var usuario = delUsuario?.Trim();
        return string.IsNullOrEmpty(usuario) ? null : usuario.Length > MaxCaracteres ? usuario[..MaxCaracteres] : usuario;
    }
}
