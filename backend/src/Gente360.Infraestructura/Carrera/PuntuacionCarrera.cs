using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <param name="MotivoNoElegible">Si no es null el curso no puntua (0 puntos, sin tocar el saldo) y este es el motivo.</param>
public sealed record CursoPuntuable(long Id, string Nombre, ModalidadCurso Modalidad, decimal Horas, string? MotivoNoElegible = null);

/// <summary>
/// Unica copia de la logica de PUNTAJE (cursos con saldo de horas y tope total de capacitacion; grados) que comparten el estudio real
/// (<see cref="EstudioCarrera"/>) y el simulador (POST /carrera/simular): asi el simulador no puede mostrar un numero que el estudio no daria.
/// El ORDEN de la entrada importa (saldo y tope se encadenan): el estudio ordena por FechaInicio y luego Id.
/// </summary>
public static class PuntuacionCarrera
{
    public static async Task<(List<LineaCalculo> Lineas, Dictionary<ModalidadCurso, decimal> Saldos)> CursosAsync(Gente360DbContext db, IReglasCarrera reglas, long inst,
        long personaId, DateOnly hoy, IEnumerable<CursoPuntuable> cursos, CancellationToken ct)
    {
        var lineas = new List<LineaCalculo>();
        var saldos = (await db.SaldosHorasCarrera.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == personaId).ToListAsync(ct))
            .GroupBy(s => s.Modalidad).ToDictionary(x => x.Key, x => x.Sum(s => s.HorasDisponibles));
        var existenteCap = await db.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.PersonaId == personaId && r.Estado == EstadoReconocimiento.Vigente && r.AtestadoTipo == "Capacitacion")
            .SumAsync(r => (decimal?)r.Puntos, ct) ?? 0m;
        var acumuladoCap = 0m;
        foreach (var c in cursos)
        {
            if (c.MotivoNoElegible is { } motivo) { lineas.Add(new("Capacitacion", c.Id, c.Nombre, 0m, 0m, motivo)); continue; }
            var modalidad = c.Modalidad;
            var regla = await reglas.VigenteParaAsync(modalidad.ToString(), hoy, ct);
            if (regla is null) { lineas.Add(new("Capacitacion", c.Id, c.Nombre, 0m, 0m, "No hay una regla de puntaje vigente para esta modalidad.")); continue; }
            var r = CalculadoraPuntosCursos.Calcular(modalidad, c.Horas, saldos.GetValueOrDefault(modalidad), regla);
            var puntos = r.Puntos;
            string? causa = null;
            if (regla.TopeTotalCapacitacion is { } tope)
            {
                var disponible = Math.Max(0m, tope - existenteCap - acumuladoCap);
                if (puntos > disponible) { puntos = disponible; causa = $"Se aplic\u00f3 el tope total de capacitaci\u00f3n ({tope} puntos)."; }
            }
            acumuladoCap += puntos;
            saldos[modalidad] = r.HorasSobrantes;
            lineas.Add(new("Capacitacion", c.Id, c.Nombre, puntos, r.HorasSobrantes, causa, regla.Id, regla.Norma, regla.AniosVigencia, modalidad, c.Horas, puntos * (regla.HorasPorPunto ?? 0m)));
        }
        return (lineas, saldos);
    }

    /// <summary>Puntua un grado: titulo requisito del puesto = 0 con causa; sin regla vigente o regla invalida = 0 con causa.</summary>
    public static async Task<LineaCalculo> GradoAsync(IReglasCarrera reglas, DateOnly hoy, long id, string titulo, NivelGrado nivel, OrigenLicenciatura? origen,
        bool esRequisitoDelPuesto, CancellationToken ct)
    {
        if (esRequisitoDelPuesto)
        {
            var excluido = CalculadoraPuntosGrados.Calcular(nivel, origen, true, new ReglaCarrera());
            return new("GradoAcademico", id, titulo, excluido.Puntos, 0m, excluido.Causa);
        }
        try
        {
            var regla = await reglas.VigenteParaAsync(CalculadoraPuntosGrados.TipoAtestadoPara(nivel, origen), hoy, ct);
            if (regla is null) return new("GradoAcademico", id, titulo, 0m, 0m, "No hay una regla de puntaje vigente para este nivel.");
            var r = CalculadoraPuntosGrados.Calcular(nivel, origen, false, regla);
            return new("GradoAcademico", id, titulo, r.Puntos, 0m, r.Causa, regla.Id, regla.Norma, regla.AniosVigencia);
        }
        catch (ArgumentException ex)
        {
            return new("GradoAcademico", id, titulo, 0m, 0m, ex.Message);
        }
    }
}
