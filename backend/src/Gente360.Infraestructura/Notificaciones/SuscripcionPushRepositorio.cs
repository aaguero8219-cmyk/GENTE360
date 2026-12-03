using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>Suscripciones Web Push. Doble barrera: todo filtra por <c>InstitucionId == inst</c> ademas de la RLS.</summary>
public sealed class SuscripcionPushRepositorio(Gente360DbContext db) : ISuscripcionPushRepositorio
{
    public async Task GuardarAsync(long inst, SuscripcionPush s, CancellationToken ct = default)
    {
        var endpoint = s.Endpoint;
        var existente = await db.SuscripcionesPush.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Endpoint == endpoint, ct);
        if (existente is not null)
        {
            Actualizar(existente, s);
            await db.SaveChangesAsync(ct);
            return;
        }

        s.InstitucionId = inst;
        try
        {
            db.SuscripcionesPush.Add(s);
            await db.SaveChangesAsync(ct); // ux_suscripcion_endpoint rechaza la carrera aqui
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(s).State = EntityState.Detached;
            var ganador = await db.SuscripcionesPush.FirstAsync(x => x.InstitucionId == inst && x.Endpoint == endpoint, ct);
            Actualizar(ganador, s);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task DesactivarAsync(long inst, long usuarioId, string endpoint, CancellationToken ct = default)
    {
        // Con seguimiento (no ExecuteUpdate) para no dejar entidades obsoletas en el contexto.
        var filas = await db.SuscripcionesPush
            .Where(x => x.InstitucionId == inst && x.UsuarioId == usuarioId && x.Endpoint == endpoint && x.Activa)
            .ToListAsync(ct);
        foreach (var f in filas) f.Activa = false;
        if (filas.Count > 0) await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SuscripcionPush>> ActivasDeUsuarioAsync(long inst, long usuarioId, CancellationToken ct = default) =>
        await db.SuscripcionesPush.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.UsuarioId == usuarioId && x.Activa)
            .OrderBy(x => x.Id).ToListAsync(ct);

    private static void Actualizar(SuscripcionPush destino, SuscripcionPush origen)
    {
        destino.UsuarioId = origen.UsuarioId;
        destino.ClaveP256dh = origen.ClaveP256dh;
        destino.ClaveAuth = origen.ClaveAuth;
        destino.Agente = origen.Agente;
        destino.Activa = true;
    }

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
