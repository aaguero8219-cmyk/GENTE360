using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

public enum ResultadoPasoCarrera { Hecho, EstadoInvalido, NoLeCorresponde }

/// <summary>Cadena de aprobacion de las solicitudes de carrera (Inc 27.1). Las escrituras bloquean la fila de la solicitud para no cruzarse con un recalculo o una resolucion.</summary>
public static class CadenaCarrera
{
    /// <summary>Copia los pasos vigentes del tipo a la solicitud, dentro de la transaccion del llamador. El paso cuyo aprobador es el solicitante queda Omitido.</summary>
    public static async Task CopiarAsync(Gente360DbContext db, SolicitudCarrera sol, CancellationToken ct)
    {
        if (sol.TipoAprobacionId is not { } tipo) return;
        var pasos = await db.PasosAprobacionTipo.AsNoTracking().Where(p => p.InstitucionId == sol.InstitucionId && p.TipoAprobacionId == tipo)
            .OrderBy(p => p.Orden).ThenBy(p => p.AprobadorPersonaId).ToListAsync(ct);
        db.AprobacionesCarrera.AddRange(pasos.Select(p => new AprobacionCarrera
        {
            InstitucionId = sol.InstitucionId, SolicitudId = sol.Id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = p.AprobadorPersonaId == sol.PersonaId ? EstadoPasoAprobacion.Omitido : EstadoPasoAprobacion.Pendiente,
        }));
    }

    public static async Task<EstadoCadenaCarrera> LeerAsync(Gente360DbContext db, long inst, long solicitudId, CancellationToken ct) =>
        new(await db.AprobacionesCarrera.AsNoTracking().Where(a => a.InstitucionId == inst && a.SolicitudId == solicitudId)
            .OrderBy(a => a.Orden).ThenBy(a => a.AprobadorPersonaId).ToListAsync(ct));

    /// <summary>Lo aprobado deja de valer cuando cambia el estudio (recalcular o devolver); la historia queda en la bitacora.</summary>
    public static Task<int> ReiniciarAsync(Gente360DbContext db, long inst, long solicitudId, CancellationToken ct) =>
        db.AprobacionesCarrera.Where(a => a.InstitucionId == inst && a.SolicitudId == solicitudId && a.Estado != EstadoPasoAprobacion.Omitido)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Estado, EstadoPasoAprobacion.Pendiente).SetProperty(a => a.ResueltoPor, (long?)null)
                .SetProperty(a => a.Fecha, (DateTimeOffset?)null).SetProperty(a => a.Motivo, (string?)null), ct);

    /// <summary>Aprueba (motivo null) o rechaza el paso del nivel actual que le toca a la persona. El ultimo nivel no pasa por aqui: es la resolucion.</summary>
    public static async Task<(ResultadoPasoCarrera Resultado, int Orden)> ResolverPasoAsync(Gente360DbContext db, long inst, long solicitudId, long personaId, long usuarioId, string? motivoRechazo, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var estado = await db.Database.SqlQuery<string>($"SELECT estado AS \"Value\" FROM solicitud_carrera WHERE id = {solicitudId} AND institucion_id = {inst} FOR UPDATE").ToListAsync(ct);
        if (estado is not [nameof(EstadoSolicitud.EnEstudio)]) return (ResultadoPasoCarrera.EstadoInvalido, 0);
        var cadena = await LeerAsync(db, inst, solicitudId, ct);
        if (!cadena.TocaAprobar(personaId)) return (ResultadoPasoCarrera.NoLeCorresponde, 0);
        var orden = cadena.NivelActual!.Value;
        var nuevo = motivoRechazo is null ? EstadoPasoAprobacion.Aprobado : EstadoPasoAprobacion.Rechazado;
        var ahora = DateTimeOffset.UtcNow;
        await db.AprobacionesCarrera.Where(a => a.InstitucionId == inst && a.SolicitudId == solicitudId && a.Orden == orden && a.AprobadorPersonaId == personaId && a.Estado == EstadoPasoAprobacion.Pendiente)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Estado, nuevo).SetProperty(a => a.ResueltoPor, (long?)usuarioId).SetProperty(a => a.Fecha, (DateTimeOffset?)ahora).SetProperty(a => a.Motivo, motivoRechazo), ct);
        await tx.CommitAsync(ct);
        return (ResultadoPasoCarrera.Hecho, orden);
    }
}
