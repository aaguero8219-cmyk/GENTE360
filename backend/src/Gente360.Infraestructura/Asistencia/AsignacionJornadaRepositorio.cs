using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Asistencia;

public sealed class AsignacionJornadaRepositorio(Gente360DbContext db) : IAsignacionJornadaRepositorio
{
    // Doble barrera: filtra por InstitucionId ademas de la RLS.
    public Task<AsignacionJornada?> VigenteAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default) =>
        db.AsignacionesJornada.AsNoTracking().FirstOrDefaultAsync(a => a.InstitucionId == inst && a.PersonaId == personaId
            && a.VigenciaDesde <= fecha && (a.VigenciaHasta == null || a.VigenciaHasta > fecha), ct);

    public async Task<IReadOnlyList<long>> PersonasConJornadaAsync(long inst, DateOnly fecha, CancellationToken ct = default) =>
        await (from a in db.AsignacionesJornada.AsNoTracking()
               join p in db.Personas.AsNoTracking() on a.PersonaId equals p.Id
               where a.InstitucionId == inst && p.InstitucionId == inst && p.Estado == EstadoPersona.Activo
                   && a.VigenciaDesde <= fecha && (a.VigenciaHasta == null || a.VigenciaHasta > fecha)
               select a.PersonaId).Distinct().ToListAsync(ct);

    public async Task<(ResultadoAsignacion, AsignacionJornada?)> AsignarAsync(long inst, AsignacionJornada datos, CancellationToken ct = default)
    {
        if (datos.VigenciaHasta is { } h && h <= datos.VigenciaDesde) return (ResultadoAsignacion.RangoInvalido, null);
        if (!await db.Personas.AnyAsync(p => p.Id == datos.PersonaId && p.InstitucionId == inst, ct))
            return (ResultadoAsignacion.PersonaInexistente, null);
        if (!await db.Jornadas.AnyAsync(j => j.Id == datos.JornadaId && j.InstitucionId == inst && j.Activo, ct))
            return (ResultadoAsignacion.JornadaInexistente, null);

        // Validacion de servicio (mensaje claro); la restriccion de exclusion ex_asignacion_jornada_persona la respalda ante concurrencia.
        var desde = datos.VigenciaDesde;
        var hasta = datos.VigenciaHasta;
        var solapa = await db.AsignacionesJornada.AnyAsync(a => a.InstitucionId == inst && a.PersonaId == datos.PersonaId
            && (hasta == null || a.VigenciaDesde < hasta) && (a.VigenciaHasta == null || a.VigenciaHasta > desde), ct);
        if (solapa) return (ResultadoAsignacion.Solapada, null);

        datos.InstitucionId = inst;
        try
        {
            db.AsignacionesJornada.Add(datos);
            await db.SaveChangesAsync(ct);
            return (ResultadoAsignacion.Ok, datos);
        }
        catch (Exception ex) when ((ex as PostgresException ?? ex.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            db.Entry(datos).State = EntityState.Detached;
            return (ResultadoAsignacion.Solapada, null);
        }
    }

    public async Task<(ResultadoTerminar, AsignacionJornada?)> TerminarAsync(long inst, long personaId, DateOnly hasta, CancellationToken ct = default)
    {
        // La exclusion garantiza a lo sumo una asignacion abierta por persona.
        var a = await db.AsignacionesJornada.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.PersonaId == personaId && x.VigenciaHasta == null, ct);
        if (a is null) return (ResultadoTerminar.NoEncontrada, null);
        if (hasta <= a.VigenciaDesde) return (ResultadoTerminar.RangoInvalido, null);
        a.VigenciaHasta = hasta;
        await db.SaveChangesAsync(ct);
        return (ResultadoTerminar.Ok, a);
    }
}
