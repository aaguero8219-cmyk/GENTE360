using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

/// <summary>Lee (solo lectura) coberturas de ausencia de los modulos existentes; filtra por InstitucionId ademas de la RLS.</summary>
public sealed class CoberturasAsistencia(Gente360DbContext db) : ICoberturasAsistencia
{
    public async Task<CoberturasRango> DePersonaEnRangoAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        var coberturas = new List<Cobertura>();

        // Vacaciones aprobadas que traslapen el rango (dias habiles, rango inclusivo).
        var vacaciones = await db.SolicitudesVacaciones.AsNoTracking()
            .Where(s => s.InstitucionId == inst && s.PersonaId == personaId && s.Estado == EstadoSolicitud.Aprobada
                        && s.FechaDesde <= hasta && s.FechaHasta >= desde)
            .Select(s => new { s.FechaDesde, s.FechaHasta }).ToListAsync(ct);
        coberturas.AddRange(vacaciones.Select(v => new Cobertura(TipoCobertura.Vacacion, v.FechaDesde, v.FechaHasta)));

        // Incapacidades registradas (dias naturales, rango inclusivo).
        var incapacidades = await db.Incapacidades.AsNoTracking()
            .Where(i => i.InstitucionId == inst && i.PersonaId == personaId && i.Estado == EstadoIncapacidad.Registrada
                        && i.FechaInicio <= hasta && i.FechaFin >= desde)
            .Select(i => new { i.FechaInicio, i.FechaFin }).ToListAsync(ct);
        coberturas.AddRange(incapacidades.Select(i => new Cobertura(TipoCobertura.Incapacidad, i.FechaInicio, i.FechaFin)));

        // Permisos aprobados: de dia (FechaDesde/FechaHasta) o por horas (Fecha + HoraInicio/HoraFin).
        var permisos = await db.SolicitudesPermiso.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.PersonaId == personaId && p.Estado == EstadoSolicitudPermiso.Aprobada)
            .Select(p => new { p.FechaDesde, p.FechaHasta, p.Fecha, p.HoraInicio, p.HoraFin }).ToListAsync(ct);
        foreach (var p in permisos)
        {
            if (p.Fecha is { } fh && p.HoraInicio is not null && p.HoraFin is not null)
            {
                if (fh >= desde && fh <= hasta)
                    coberturas.Add(new Cobertura(TipoCobertura.PermisoHoras, fh, fh, p.HoraInicio, p.HoraFin));
            }
            else if (p.FechaDesde is { } fd && p.FechaHasta is { } ff)
            {
                if (fd <= hasta && ff >= desde)
                    coberturas.Add(new Cobertura(TipoCobertura.PermisoDia, fd, ff));
            }
        }

        var feriados = (await db.Feriados.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Activo && x.Fecha >= desde && x.Fecha <= hasta)
            .Select(x => x.Fecha).ToListAsync(ct)).ToHashSet();

        return new CoberturasRango(coberturas, feriados);
    }
}
