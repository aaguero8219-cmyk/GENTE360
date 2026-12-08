using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.HorasExtra;

public sealed class SolicitudHoraExtraRepositorio(
    Gente360DbContext db, IReloj reloj, IParametrosHoraExtraRepositorio parametros, ICadenaHorasExtraRepositorio cadenas,
    INombramientoRepositorio nombramientos, IFeriadoRepositorio feriados, IAsignacionJornadaRepositorio asignaciones,
    IJornadaRepositorio jornadas) : ISolicitudHoraExtraRepositorio
{
    public async Task<(ResultadoCrearHE Resultado, long? Id)> CrearAsync(long inst, long personaId, long proponentePersonaId,
        string justificacion, IReadOnlyList<LineaAlta> lineas, long usuarioId, CancellationToken ct = default)
    {
        if (lineas.Count == 0) return (ResultadoCrearHE.SinLineas, null);
        var hoy = reloj.HoyCR();
        if (lineas.Any(l => l.Fecha < hoy)) return (ResultadoCrearHE.FechaPasada, null);
        if (lineas.Select(l => l.Fecha).Distinct().Count() != lineas.Count)
            throw new ArgumentException("Hay fechas repetidas en las l\u00edneas.", nameof(lineas));
        if (!await db.Personas.AsNoTracking().AnyAsync(p => p.InstitucionId == inst && p.Id == personaId, ct))
            return (ResultadoCrearHE.PersonaInexistente, null);

        // Salario y unidad: snapshot del nombramiento vigente hoy (la plaza porta el monto base).
        var nom = await nombramientos.VigenteEnAsync(inst, personaId, hoy, ct);
        decimal? monto = nom?.PlazaId is { } plazaId
            ? await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst && p.Id == plazaId)
                .Select(p => p.MontoBase).FirstOrDefaultAsync(ct)
            : null;
        if (nom is null || monto is not > 0m) return (ResultadoCrearHE.SinSalarioBase, null);

        var par = await parametros.ObtenerOEfimeroAsync(inst, ct);

        // Horario por dia de la semana de la jornada vigente (sin jornada: se asume L-V laborable, sin horas conocidas).
        var diasJornada = new Dictionary<DiaSemana, JornadaDia>();
        var asig = await asignaciones.VigenteAsync(inst, personaId, hoy, ct);
        if (asig is not null)
            foreach (var d in await jornadas.DiasAsync(inst, asig.JornadaId, ct)) diasJornada[d.DiaSemana] = d;
        var tieneJornada = diasJornada.Count > 0;
        var holidays = await feriados.FechasActivasAsync(inst, lineas.Min(l => l.Fecha.Year), lineas.Max(l => l.Fecha.Year), ct);

        var solicitud = new SolicitudHoraExtra
        {
            InstitucionId = inst, PersonaId = personaId, UnidadId = nom.UnidadId, ProponentePersonaId = proponentePersonaId,
            Justificacion = justificacion, SalarioBaseSnapshot = monto.Value, DivisorSnapshot = par.DivisorHoras,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        var detalles = new List<DetalleHoraExtra>();
        foreach (var l in lineas.OrderBy(x => x.Fecha))
        {
            var ds = (DiaSemana)(l.Fecha.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)l.Fecha.DayOfWeek);
            var dia = diasJornada.GetValueOrDefault(ds);
            var laborable = tieneJornada ? dia is { EsLaborable: true } : ds <= DiaSemana.Viernes;
            var tipo = holidays.Contains(l.Fecha) || !laborable ? TipoHoraExtra.FeriadoDescanso : TipoHoraExtra.Ordinaria;
            var factor = tipo == TipoHoraExtra.Ordinaria ? par.FactorOrdinaria : par.FactorFeriadoDescanso;
            var horasJornada = dia is { EsLaborable: true } ? HorasLaborables(dia) : 0m;
            detalles.Add(new DetalleHoraExtra
            {
                InstitucionId = inst, Fecha = l.Fecha, Horas = l.Horas, Tipo = tipo, FactorAplicado = factor,
                CostoEstimado = CalculadoraHoraExtra.Costo(solicitud.SalarioBaseSnapshot, solicitud.DivisorSnapshot, factor, l.Horas),
                ExcedeTope = horasJornada + l.Horas > par.TopeHorasDia,
            });
        }
        solicitud.TotalHoras = detalles.Sum(x => x.Horas);
        solicitud.CostoEstimadoTotal = detalles.Sum(x => x.CostoEstimado);

        // Snapshot de la cadena. Sin cadena, inactiva o sin pasos: nace Aprobada (sin filas de aprobacion).
        IReadOnlyList<PasoAprobacionHorasExtra> pasos = [];
        if (par.TipoAprobacionId is { } tid && await cadenas.ObtenerAsync(inst, tid, ct) is { Tipo.Activo: true } c)
            pasos = c.Pasos;
        solicitud.Estado = pasos.Count > 0 ? EstadoSolicitudHoraExtra.EnAprobacion : EstadoSolicitudHoraExtra.Aprobada;
        solicitud.NivelActual = pasos.Count > 0 ? 1 : 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesHoraExtra.Add(solicitud);
        await db.SaveChangesAsync(ct);
        foreach (var d in detalles) d.SolicitudId = solicitud.Id;
        db.DetallesHoraExtra.AddRange(detalles);
        db.AprobacionesHoraExtra.AddRange(pasos.Select(p => new AprobacionHoraExtra
        {
            InstitucionId = inst, SolicitudId = solicitud.Id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = EstadoPasoAprobacionHE.Pendiente,
        }));
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, UsuarioId = usuarioId, Accion = "solicitud_hora_extra_alta",
            Entidad = nameof(SolicitudHoraExtra).ToLowerInvariant(),
            EntidadId = solicitud.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new
            {
                personaId, proponentePersonaId, estado = solicitud.Estado.ToString(), totalHoras = solicitud.TotalHoras,
                costoEstimadoTotal = solicitud.CostoEstimadoTotal, lineas = detalles.Count, pasos = pasos.Count,
            }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (ResultadoCrearHE.Creada, solicitud.Id);
    }

    /// <summary>Horas de la jornada del dia: salida - entrada - almuerzo (si hay).</summary>
    private static decimal HorasLaborables(JornadaDia d)
    {
        var total = (decimal)(d.HoraSalida - d.HoraEntrada).TotalHours;
        if (d.InicioAlmuerzo is { } i && d.FinAlmuerzo is { } f && f > i) total -= (decimal)(f - i).TotalHours;
        return Math.Max(total, 0m);
    }

    public async Task<SolicitudHoraExtraDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var cab = await db.SolicitudesHoraExtra.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (cab is null) return null;
        var lineas = await db.DetallesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id).OrderBy(x => x.Fecha).ToListAsync(ct);
        var cadena = await db.AprobacionesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id).OrderBy(x => x.Orden).ThenBy(x => x.Id).ToListAsync(ct);
        return new SolicitudHoraExtraDetalle(cab, lineas, cadena);
    }

    public async Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorProponenteAsync(long inst, long proponentePersonaId, CancellationToken ct = default) =>
        await db.SolicitudesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.ProponentePersonaId == proponentePersonaId)
            .OrderByDescending(x => x.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorInstitucionAsync(long inst, EstadoSolicitudHoraExtra? estado, CancellationToken ct = default) =>
        await db.SolicitudesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (estado == null || x.Estado == estado))
            .OrderByDescending(x => x.Id).ToListAsync(ct);
}
