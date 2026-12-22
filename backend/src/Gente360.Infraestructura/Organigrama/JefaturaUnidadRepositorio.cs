using Gente360.Dominio.Comun;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Organigrama;

public sealed class JefaturaUnidadRepositorio(Gente360DbContext db, IReloj reloj) : IJefaturaUnidadRepositorio
{
    public Task<JefaturaUnidad?> VigenteAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct) =>
        db.JefaturasUnidad.AsNoTracking().FirstOrDefaultAsync(j => j.InstitucionId == inst && j.UnidadId == unidadId
            && j.VigenciaDesde <= fecha && (j.VigenciaHasta == null || j.VigenciaHasta > fecha), ct);

    public async Task<IReadOnlyList<JefaturaUnidad>> HistoriaAsync(long inst, long unidadId, CancellationToken ct) =>
        await db.JefaturasUnidad.AsNoTracking().Where(j => j.InstitucionId == inst && j.UnidadId == unidadId)
            .OrderBy(j => j.VigenciaDesde).ThenBy(j => j.Id).ToListAsync(ct);

    public async Task<ResultadoJefatura> AsignarAsync(long inst, long usuarioId, long unidadId, long personaId,
        DateOnly desde, DateOnly? hasta, string? obs, CancellationToken ct)
    {
        if (hasta is { } h && h <= desde) return ResultadoJefatura.RangoInvalido;
        if (obs?.Trim() is { Length: > 500 }) return ResultadoJefatura.DatosInvalidos;
        if (!await db.Unidades.AnyAsync(u => u.Id == unidadId && u.InstitucionId == inst, ct)) return ResultadoJefatura.UnidadInvalida;
        if (!await db.Personas.AnyAsync(p => p.Id == personaId && p.InstitucionId == inst, ct)) return ResultadoJefatura.PersonaInvalida;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.JefaturasUnidad.Add(new JefaturaUnidad
            {
                InstitucionId = inst, UnidadId = unidadId, PersonaId = personaId, VigenciaDesde = desde, VigenciaHasta = hasta,
                Observacion = string.IsNullOrWhiteSpace(obs) ? null : obs.Trim(), RegistradoPor = usuarioId, FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct); // el EXCLUDE rechaza el solape aqui
            await RecalcularCacheAsync(inst, unidadId, ct);
            await tx.CommitAsync(ct);
            return ResultadoJefatura.Asignada;
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            db.ChangeTracker.Clear();
            return ResultadoJefatura.Solapada;
        }
    }

    public async Task<ResultadoCierreJefatura> CerrarAsync(long inst, long usuarioId, long id, DateOnly hasta, CancellationToken ct)
    {
        var j = await db.JefaturasUnidad.FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (j is null) return ResultadoCierreJefatura.NoExiste;
        var anular = hasta <= j.VigenciaDesde;
        if (anular && j.VigenciaDesde <= reloj.HoyCR()) return ResultadoCierreJefatura.RangoInvalido;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (anular) db.JefaturasUnidad.Remove(j); else j.VigenciaHasta = hasta;
            await db.SaveChangesAsync(ct); // el EXCLUDE rechaza aqui una extension que choque con la siguiente
            await RecalcularCacheAsync(inst, j.UnidadId, ct);
            await tx.CommitAsync(ct);
            return anular ? ResultadoCierreJefatura.Anulada : ResultadoCierreJefatura.Cerrada;
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            db.ChangeTracker.Clear();
            return ResultadoCierreJefatura.Solapada;
        }
    }

    /// <summary>Deja Unidad.JefaturaPersonaId = persona vigente a hoy (o null si ninguna).</summary>
    private async Task RecalcularCacheAsync(long inst, long unidadId, CancellationToken ct)
    {
        var hoy = reloj.HoyCR();
        var vigente = await db.JefaturasUnidad.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.UnidadId == unidadId && x.VigenciaDesde <= hoy && (x.VigenciaHasta == null || x.VigenciaHasta > hoy))
            .Select(x => (long?)x.PersonaId).FirstOrDefaultAsync(ct);
        await db.Unidades.Where(u => u.Id == unidadId && u.InstitucionId == inst)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.JefaturaPersonaId, vigente), ct);
    }

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
