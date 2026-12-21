using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Reportes;

/// <summary>
/// Historico consolidado por persona. REGLA: toda consulta filtra explicitamente por
/// <c>InstitucionId == inst</c> ademas de la RLS (doble barrera multi-institucion).
/// </summary>
public sealed class ExpedienteHistoricoConsulta(Gente360DbContext db, ISaldoVacacionesServicio saldos) : IExpedienteHistoricoConsulta
{
    public async Task<ExpedienteHistorico> ObtenerAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default)
    {
        var persona = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Id == personaId)
            .Select(p => new { p.NumeroIdentificacion, p.Nombre, p.PrimerApellido, p.SegundoApellido })
            .FirstOrDefaultAsync(ct);
        if (persona is null)
            return new ExpedienteHistorico("", "", corte, [], new DuracionHistorica(0, 0, 0), [], [], [], 0m, false);

        var nombre = string.Join(' ', new[] { persona.Nombre, persona.PrimerApellido, persona.SegundoApellido }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst)
            .Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var noms = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PersonaId == personaId)
            .OrderBy(n => n.VigenciaDesde).ThenBy(n => n.Id).ToListAsync(ct);
        var nombramientos = new List<NombramientoHistorico>();
        var diasTotales = 0;
        foreach (var n in noms)
        {
            var a = CalculadoraAntiguedad.Calcular(n.VigenciaDesde, n.VigenciaHasta ?? corte, []);
            diasTotales += a.DiasTotales;
            nombramientos.Add(new NombramientoHistorico(n.Puesto, n.Clase, n.Especialidad,
                n.UnidadId is { } u && unidades.TryGetValue(u, out var un) ? un : null,
                n.Jornada, n.Condicion.ToString(), n.NumeroAccionPersonal, n.VigenciaDesde, n.VigenciaHasta,
                a.Anios, a.Meses, a.Semanas * 7 + a.Dias));
        }
        // Total: suma de dias naturales de los tramos, expresada desde una base fija (R-24-5).
        var baseTotal = new DateOnly(2000, 1, 1);
        var t = CalculadoraAntiguedad.Calcular(baseTotal, baseTotal.AddDays(diasTotales), []);
        var duracionTotal = new DuracionHistorica(t.Anios, t.Meses, t.Semanas * 7 + t.Dias);

        var tipos = await db.TiposIncapacidad.AsNoTracking().Where(x => x.InstitucionId == inst)
            .Select(x => new { x.Id, x.Nombre, x.Emisora }).ToDictionaryAsync(x => x.Id, ct);
        var incs = await db.Incapacidades.AsNoTracking()
            .Where(i => i.InstitucionId == inst && i.PersonaId == personaId)
            .OrderBy(i => i.FechaInicio).ThenBy(i => i.Id)
            .Select(i => new { i.TipoIncapacidadId, i.FechaInicio, i.FechaFin, i.Dias, i.Boleta, i.Estado }).ToListAsync(ct);
        var incapacidades = incs.Select(i =>
        {
            tipos.TryGetValue(i.TipoIncapacidadId, out var tp);
            return new IncapacidadHistorica(tp?.Nombre ?? "", tp?.Emisora.ToString() ?? "", i.FechaInicio, i.FechaFin,
                i.Dias, i.Boleta, i.Estado.ToString());
        }).ToList();

        var grados = await db.GradosAcademicos.AsNoTracking()
            .Where(g => g.InstitucionId == inst && g.PersonaId == personaId)
            .Select(g => new { g.Titulo, g.InstitucionEducativaId, g.FechaReconocimiento, g.EstadoVerificacion }).ToListAsync(ct);
        var entidades = await db.InstitucionesEducativas.AsNoTracking()
            .Where(e => grados.Select(g => g.InstitucionEducativaId).Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.Nombre, ct);
        var caps = await db.Capacitaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.PersonaId == personaId)
            .Select(c => new { c.Nombre, c.EntidadOrganizadora, c.FechaReconocimiento, c.FechaVencimiento, c.EstadoVerificacion }).ToListAsync(ct);
        var cursos = grados.Select(g => new CursoReconocidoHistorico("Grado", g.Titulo,
                entidades.TryGetValue(g.InstitucionEducativaId, out var e) ? e : null,
                g.FechaReconocimiento, g.FechaReconocimiento?.Year, null, g.EstadoVerificacion.ToString()))
            .Concat(caps.Select(c => new CursoReconocidoHistorico("Capacitacion", c.Nombre, c.EntidadOrganizadora,
                c.FechaReconocimiento, c.FechaReconocimiento?.Year, c.FechaVencimiento, c.EstadoVerificacion.ToString())))
            .OrderBy(c => c.FechaReconocimiento ?? DateOnly.MaxValue).ThenBy(c => c.Descripcion, StringComparer.Ordinal)
            .ToList();

        var saldo = await saldos.CalcularAsync(inst, personaId, corte, ct);
        var vacaciones = saldo.Periodos.Select(p => new PeriodoVacacionesHistorico(p.AnioOrdinal, p.FechaInicio, p.FechaFin,
            p.Devengado, p.Consumido, p.Reintegrado, p.Disponible, p.Cerrado)).ToList();

        return new ExpedienteHistorico(persona.NumeroIdentificacion, nombre, corte, nombramientos, duracionTotal,
            incapacidades, cursos, vacaciones, saldo.TotalDisponible, saldo.TienePrograma);
    }
}
