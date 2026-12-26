using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

public sealed record ResultadoSiembra(int Creados, int Existentes, int PorValidar, int Historicos, IReadOnlyList<string> Detalle);

/// <summary>
/// Siembra reconocimientos (Origen=Local) desde los campos que RH ya digito en atestados VERIFICADOS (HU-CAR-29, una sola fuente de verdad):
/// Capacitacion.FechaReconocimiento/FechaVencimiento y GradoAcademico.FechaReconocimiento (el grado no tiene vencimiento: se calcula con la regla).
/// La fecha de reconocimiento es el rige. Puntos: grado = PuntosPorUnidad de la regla del nivel; curso = horas / horas por punto, con el maximo por
/// actividad. Sin regla/valor del punto vigentes al rige, o sin puntos calculables, el atestado queda POR VALIDAR (se reporta, no se guarda).
/// Idempotente: salta los atestados que ya tienen un reconocimiento Local. No genera novedad a planilla.
/// </summary>
public sealed class SembradorReconocimientosExistentes(Gente360DbContext db, IReconocimientoRepositorio repo)
{
    public async Task<ResultadoSiembra> SembrarAsync(long inst, DateOnly hoy, CancellationToken ct = default)
    {
        var candidatos = new List<(string Tipo, long Id, long PersonaId, string Nombre, string TipoRegla, decimal? PuntosDirectos, decimal Horas, DateOnly Rige, DateOnly? Vence)>();

        var grados = await db.GradosAcademicos.AsNoTracking()
            .Where(g => g.InstitucionId == inst && g.EstadoVerificacion == EstadoVerificacion.Verificado && g.FechaReconocimiento != null)
            .Join(db.NivelesAcademicos, g => g.NivelAcademicoId, n => n.Id, (g, n) => new { g.Id, g.PersonaId, g.Titulo, Nivel = n.Nombre, Rige = g.FechaReconocimiento!.Value }).ToListAsync(ct);
        foreach (var g in grados) candidatos.Add(("GradoAcademico", g.Id, g.PersonaId, g.Titulo, g.Nivel, null, 0, g.Rige, null));

        var cursos = await db.Capacitaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.EstadoVerificacion == EstadoVerificacion.Verificado && c.FechaReconocimiento != null)
            .Select(c => new { c.Id, c.PersonaId, c.Nombre, c.Modalidad, c.Horas, Rige = c.FechaReconocimiento!.Value, c.FechaVencimiento }).ToListAsync(ct);
        foreach (var c in cursos) candidatos.Add(("Capacitacion", c.Id, c.PersonaId, c.Nombre, c.Modalidad.ToString(), null, c.Horas, c.Rige, c.FechaVencimiento));

        int creados = 0, existentes = 0, porValidar = 0, historicos = 0;
        var detalle = new List<string>();
        foreach (var x in candidatos)
        {
            if (await repo.ExisteReconocimientoLocalAsync(x.Tipo, x.Id, ct)) { existentes++; continue; }
            var regla = await db.ReglasCarrera.AsNoTracking()
                .Where(r => r.InstitucionId == inst && r.TipoAtestado == x.TipoRegla && r.VigenteDesde <= x.Rige && (r.VigenteHasta == null || r.VigenteHasta >= x.Rige))
                .OrderByDescending(r => r.VigenteDesde).FirstOrDefaultAsync(ct);
            var valor = await db.ValoresPuntoCarrera.AsNoTracking()
                .Where(v => v.InstitucionId == inst && v.VigenteDesde <= x.Rige && (v.VigenteHasta == null || v.VigenteHasta >= x.Rige))
                .OrderByDescending(v => v.VigenteDesde).FirstOrDefaultAsync(ct);
            decimal puntos = 0;
            if (regla is not null)
            {
                puntos = x.Tipo == "GradoAcademico"
                    ? regla.PuntosPorUnidad ?? 0
                    : regla.HorasPorPunto is > 0 ? Math.Round(x.Horas / regla.HorasPorPunto.Value, 2, MidpointRounding.ToZero) : 0;
                if (x.Tipo == "Capacitacion" && regla.MaxPuntosPorActividad is { } max && puntos > max) puntos = max;
            }
            var fin = x.Vence ?? (regla is { AniosVigencia: > 0 } ? CalculadoraFechasCarrera.UltimoDiaPago(x.Rige, regla.AniosVigencia) : (DateOnly?)null);
            if (regla is null || valor is null || puntos <= 0 || fin is null || fin < x.Rige)
            {
                porValidar++;
                detalle.Add($"{x.Tipo} {x.Id} ({x.Nombre}): sin regla, valor del punto, puntos o vencimiento calculables al {x.Rige:yyyy-MM-dd}; queda por validar.");
                continue;
            }
            var historico = fin < hoy;
            await repo.CrearAsync(new ReconocimientoCarrera
            {
                InstitucionId = inst, PersonaId = x.PersonaId, AtestadoTipo = x.Tipo, AtestadoId = x.Id, Origen = OrigenReconocimiento.Local,
                Puntos = puntos, Rige = x.Rige, UltimoDiaPago = fin, SinVencimiento = false, ReglaAplicadaId = regla.Id, ValorPuntoSnapshot = valor.Monto,
                NormaSustento = regla.Norma, Estado = historico ? EstadoReconocimiento.Historico : EstadoReconocimiento.Vigente,
                CausaCierre = historico ? CausaCierre.Vencimiento : null,
            }, ct);
            creados++;
            if (historico) historicos++;
        }
        return new(creados, existentes, porValidar, historicos, detalle);
    }
}
