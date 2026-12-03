using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Notificaciones in-app. REGLA: toda consulta filtra explicitamente por <c>InstitucionId == inst</c> ademas de
/// la RLS (doble barrera multi-institucion). La creacion es idempotente por (institucion, clave_dedup).
/// </summary>
public sealed class NotificacionRepositorio(Gente360DbContext db) : INotificacionRepositorio
{
    public async Task<bool> CrearSiAusenteAsync(long inst, Notificacion n, CancellationToken ct = default)
    {
        var clave = n.ClaveDedup;
        if (await db.Notificaciones.AnyAsync(x => x.InstitucionId == inst && x.ClaveDedup == clave, ct))
            return false;

        n.InstitucionId = inst;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Notificaciones.Add(n);
            await db.SaveChangesAsync(ct); // ux_notificacion_institucion_clave rechaza la carrera aqui
            await tx.CommitAsync(ct);
            return true;
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(n).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<(IReadOnlyList<Notificacion> Items, int Total)> MiasAsync(
        long inst, long usuarioId, bool soloNoLeidas, int pagina, int tamano, CancellationToken ct = default)
    {
        var q = db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst && x.UsuarioId == usuarioId);
        if (soloNoLeidas) q = q.Where(x => !x.Leida);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id)
            .Skip(Math.Max(0, pagina - 1) * tamano).Take(tamano).ToListAsync(ct);
        return (items, total);
    }

    public Task<int> ConteoNoLeidasAsync(long inst, long usuarioId, CancellationToken ct = default) =>
        db.Notificaciones.CountAsync(x => x.InstitucionId == inst && x.UsuarioId == usuarioId && !x.Leida, ct);

    public async Task<bool> MarcarLeidaAsync(long inst, long usuarioId, long id, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var n = await db.Notificaciones.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.UsuarioId == usuarioId && x.Id == id, ct);
        if (n is null) return false;
        if (!n.Leida)
        {
            n.Leida = true;
            n.FechaLeida = ahora;
            await db.SaveChangesAsync(ct);
        }
        return true;
    }

    public Task<int> LeerTodasAsync(long inst, long usuarioId, DateTimeOffset ahora, CancellationToken ct = default) =>
        db.Notificaciones.Where(x => x.InstitucionId == inst && x.UsuarioId == usuarioId && !x.Leida)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Leida, true).SetProperty(x => x.FechaLeida, ahora), ct);

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
