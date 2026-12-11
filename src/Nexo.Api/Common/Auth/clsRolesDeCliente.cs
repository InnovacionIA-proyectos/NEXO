namespace Nexo.Api.Common.Auth;

/// <summary>
/// Roles que trabajan con los términos de un cliente. Una sola lista para escribir en el Diccionario del cliente y para buscar
/// el cliente al que se le asigna el término: quien puede guardar el término tiene que poder encontrar al cliente.
/// </summary>
public static class clsRolesDeCliente
{
    public const string DiccionarioYBusqueda = "Comercial,AdminBiblioteca,AdminTarifas,Admin";
}
