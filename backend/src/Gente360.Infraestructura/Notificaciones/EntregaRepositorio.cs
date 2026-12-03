using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>Cola de entregas por canal. Doble barrera: todo filtra por <c>InstitucionId == inst</c> ademas de la RLS.</summary>
public sealed class EntregaRepositorio(Gente360DbContext db, TimeProvider? reloj = null) : IEntregaRepositorio
{
    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;

    public async Task EncolarAsync(long inst, long notificacionId, IReadOnlyList<CanalEntrega> canales, CancellationToken ct = default)
    {
        if (canales.Count == 0) return;
        var ahora = _reloj.GetUtcNow();
        foreach (var canal in canales.Distinct())
            db.EntregasNotificacion.Add(new EntregaNotificacion
            {
                InstitucionId = inst,
                NotificacionId = notificacionId,
                Canal = canal,
                Estado = EstadoEntrega.Pendiente,
                Intentos = 0,
                FechaCreacion = ahora,
            });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<EntregaNotificacion>> PendientesAsync(long inst, int tope, CancellationToken ct = default) =>
        await db.EntregasNotificacion
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEntrega.Pendiente)
            .OrderBy(e => e.Id).Take(tope).ToListAsync(ct);

    public async Task ActualizarEntregaAsync(long inst, EntregaNotificacion e, CancellationToken ct = default)
    {
        var fila = await db.EntregasNotificacion.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == e.Id, ct);
        if (fila is null) return;
        fila.Estado = e.Estado;
        fila.Intentos = e.Intentos;
        fila.UltimoError = e.UltimoError;
        fila.FechaEnvio = e.FechaEnvio;
        await db.SaveChangesAsync(ct);
    }
}
