using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Nexo.Application.CasosDeUso.MapeoExcel.Desglose;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Infrastructure.Persistence;

namespace Nexo.Infrastructure.Catalogos.Adaptadores;

/// <summary>Los desgloses confirmados por cliente y campo sobre <c>tbl_desgloses_cliente</c> y <c>tbl_instrucciones_desglose_cliente</c>.</summary>
public sealed class clsEfDesglosesClienteRepository(clsNexoDbContext db) : IDesglosesClienteRepository
{
    public async Task<IReadOnlyList<clsDesgloseCliente>> ListarAsync(Guid clienteId, string campo, CancellationToken ct) =>
        await db.DesglosesCliente.AsNoTracking().Where(d => d.ClienteId == clienteId && d.Campo == campo).ToListAsync(ct);

    public Task<clsInstruccionesDesgloseCliente?> ObtenerInstruccionesAsync(Guid clienteId, string campo, CancellationToken ct) =>
        db.InstruccionesDesgloseCliente.AsNoTracking().FirstOrDefaultAsync(i => i.ClienteId == clienteId && i.Campo == campo, ct);

    public async Task<IReadOnlyList<clsDesgloseCliente>> ListarParaEditarAsync(Guid clienteId, string campo, CancellationToken ct) =>
        await db.DesglosesCliente.Where(d => d.ClienteId == clienteId && d.Campo == campo).ToListAsync(ct);

    public Task<clsInstruccionesDesgloseCliente?> ObtenerInstruccionesParaEditarAsync(Guid clienteId, string campo, CancellationToken ct) =>
        db.InstruccionesDesgloseCliente.FirstOrDefaultAsync(i => i.ClienteId == clienteId && i.Campo == campo, ct);

    public Task<bool> ClienteExisteAsync(Guid clienteId, CancellationToken ct) =>
        db.Clientes.AsNoTracking().AnyAsync(c => c.Id == clienteId, ct);

    public void Agregar(clsDesgloseCliente desglose) => db.DesglosesCliente.Add(desglose);
    public void Eliminar(clsDesgloseCliente desglose) => db.DesglosesCliente.Remove(desglose);
    public void AgregarInstrucciones(clsInstruccionesDesgloseCliente instrucciones) => db.InstruccionesDesgloseCliente.Add(instrucciones);
    public void EliminarInstrucciones(clsInstruccionesDesgloseCliente instrucciones) => db.InstruccionesDesgloseCliente.Remove(instrucciones);

    // 2601 y 2627: violación de un índice único / de una restricción única.
    public bool EsChoqueUnico(Exception error) =>
        error is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } };

    public void DescartarCambiosPendientes() => db.ChangeTracker.Clear();
}
