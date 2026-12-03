using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>Cursor de la bitacora por institucion. Doble barrera: filtra por <c>InstitucionId == inst</c> ademas de la RLS.</summary>
public sealed class CursorNotificacionRepositorio(Gente360DbContext db, TimeProvider? reloj = null) : ICursorNotificacionRepositorio
{
    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;

    public async Task<CursorNotificacion> ObtenerOCrearAsync(long inst, CancellationToken ct = default)
    {
        var c = await db.CursoresNotificacion.FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (c is not null) return c;
        c = new CursorNotificacion { InstitucionId = inst, UltimaBitacoraId = 0, FechaActualizacion = _reloj.GetUtcNow() };
        db.CursoresNotificacion.Add(c);
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task GuardarCursorAsync(long inst, CursorNotificacion c, CancellationToken ct = default)
    {
        var fila = await db.CursoresNotificacion.FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (fila is null)
        {
            c.InstitucionId = inst;
            c.FechaActualizacion = _reloj.GetUtcNow();
            db.CursoresNotificacion.Add(c);
        }
        else
        {
            fila.UltimaBitacoraId = c.UltimaBitacoraId;
            fila.FechaDigest = c.FechaDigest;
            fila.FechaActualizacion = _reloj.GetUtcNow();
        }
        await db.SaveChangesAsync(ct);
    }
}
