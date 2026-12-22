using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Organigrama;

public sealed class DelegacionRepositorio(Gente360DbContext db) : IDelegacionRepositorio
{
    public async Task<IReadOnlyList<DelegacionAprobacion>> VigentesDeDeleganteAsync(long inst, long deleganteId, DateOnly fecha, CancellationToken ct) =>
        await db.DelegacionesAprobacion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaDeleganteId == deleganteId
                && x.VigenciaDesde <= fecha && (x.VigenciaHasta == null || x.VigenciaHasta > fecha))
            .OrderBy(x => x.VigenciaDesde).ThenBy(x => x.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<DelegacionAprobacion>> ListarAsync(long inst, long? personaId, CancellationToken ct) =>
        await db.DelegacionesAprobacion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (personaId == null || x.PersonaDeleganteId == personaId || x.PersonaSuplenteId == personaId))
            .OrderBy(x => x.VigenciaDesde).ThenBy(x => x.Id).ToListAsync(ct);

    public async Task<ResultadoDelegacion> CrearAsync(DelegacionAprobacion d, long usuarioId, CancellationToken ct)
    {
        if (d.PersonaDeleganteId == d.PersonaSuplenteId) return ResultadoDelegacion.AutoDelegacion;
        if (d.VigenciaHasta is { } h && h <= d.VigenciaDesde) return ResultadoDelegacion.RangoInvalido;
        var inst = d.InstitucionId;
        var tipo = d.Alcance == AlcanceDelegacion.PorTramite ? d.TipoTramite?.Trim() : null;
        if (d.Alcance == AlcanceDelegacion.PorTramite && string.IsNullOrEmpty(tipo)) return ResultadoDelegacion.TramiteInvalido;
        if (tipo is { Length: > 50 } || d.Observacion?.Trim() is { Length: > 500 }) return ResultadoDelegacion.DatosInvalidos;
        var personas = await db.Personas.Where(p => p.InstitucionId == inst && (p.Id == d.PersonaDeleganteId || p.Id == d.PersonaSuplenteId)).CountAsync(ct);
        if (personas != 2) return ResultadoDelegacion.PersonaInvalida;

        // Solape (hasta nulo = infinito): existente.desde < nuevo.hasta Y nuevo.desde < existente.hasta, mismo delegante y mismo alcance/tipo.
        var desde = d.VigenciaDesde;
        var hasta = d.VigenciaHasta;
        var solapa = await db.DelegacionesAprobacion.AnyAsync(x => x.InstitucionId == inst
            && x.PersonaDeleganteId == d.PersonaDeleganteId && x.Alcance == d.Alcance && x.TipoTramite == tipo
            && (hasta == null || x.VigenciaDesde < hasta) && (x.VigenciaHasta == null || x.VigenciaHasta > desde), ct);
        if (solapa) return ResultadoDelegacion.SolapeTotal;

        d.TipoTramite = tipo;
        d.Origen = OrigenDelegacion.Manual;
        d.Observacion = string.IsNullOrWhiteSpace(d.Observacion) ? null : d.Observacion.Trim();
        d.RegistradoPor = usuarioId;
        d.FechaCreacion = DateTimeOffset.UtcNow;
        db.DelegacionesAprobacion.Add(d);
        await db.SaveChangesAsync(ct);
        return ResultadoDelegacion.Creada;
    }

    public async Task<bool> EliminarAsync(long inst, long usuarioId, long id, CancellationToken ct) =>
        await db.DelegacionesAprobacion.Where(x => x.Id == id && x.InstitucionId == inst).ExecuteDeleteAsync(ct) > 0;
}
