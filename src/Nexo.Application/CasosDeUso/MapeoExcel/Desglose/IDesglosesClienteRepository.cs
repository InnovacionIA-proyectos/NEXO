using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.MapeoExcel.Desglose;

/// <summary>Los desgloses que una persona confirmó por cliente y campo, y su explicación (<c>tbl_desgloses_cliente</c> y <c>tbl_instrucciones_desglose_cliente</c>).</summary>
public interface IDesglosesClienteRepository
{
    /// <summary>Sin seguimiento: los desgloses de un cliente y campo.</summary>
    Task<IReadOnlyList<clsDesgloseCliente>> ListarAsync(Guid clienteId, string campo, CancellationToken ct);

    /// <summary>Sin seguimiento: la explicación guardada; null si no hay.</summary>
    Task<clsInstruccionesDesgloseCliente?> ObtenerInstruccionesAsync(Guid clienteId, string campo, CancellationToken ct);

    /// <summary>Con seguimiento y de una sola vez, para guardar sin una consulta por texto.</summary>
    Task<IReadOnlyList<clsDesgloseCliente>> ListarParaEditarAsync(Guid clienteId, string campo, CancellationToken ct);

    /// <summary>Con seguimiento; null si no hay.</summary>
    Task<clsInstruccionesDesgloseCliente?> ObtenerInstruccionesParaEditarAsync(Guid clienteId, string campo, CancellationToken ct);

    Task<bool> ClienteExisteAsync(Guid clienteId, CancellationToken ct);

    void Agregar(clsDesgloseCliente desglose);
    void Eliminar(clsDesgloseCliente desglose);
    void AgregarInstrucciones(clsInstruccionesDesgloseCliente instrucciones);
    void EliminarInstrucciones(clsInstruccionesDesgloseCliente instrucciones);

    /// <summary>Si el error de guardado es una violación de un índice único (otra petición insertó primero lo mismo).</summary>
    bool EsChoqueUnico(Exception error);

    /// <summary>Descarta lo pendiente de guardar para poder volver a consultar tras un choque.</summary>
    void DescartarCambiosPendientes();
}
