using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class SaldoVacacionesServicio(
    IPersonaRepositorio personas,
    IPeriodoNoComputableRepositorio noComputables,
    IProgramaVacacionesRepositorio programas,
    IPeriodoVacacionesRepositorio periodos,
    IReloj? reloj = null,
    IReconocimientoAnualidadRepositorio? anualidades = null) : ISaldoVacacionesServicio
{
    public async Task<SaldoVacaciones> CalcularAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default)
    {
        var persona = await personas.ObtenerAsync(inst, personaId, ct);
        if (persona?.ProgramaVacacionesId is not { } programaId) return new SaldoVacaciones([], 0m, false);
        var programa = await programas.ObtenerAsync(inst, programaId, ct);
        if (programa is null) return new SaldoVacaciones([], 0m, false);

        var antiguedad = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, await noComputables.ListarAsync(inst, personaId, ct));
        var meses = anualidades is null ? null
            : TiempoReconocido.Meses(persona.FechaBaseAntiguedad, persona.FechaIngreso, await anualidades.ListarAsync(inst, personaId, ct));
        var calculados = MaterializadorPeriodos.Materializar(persona.FechaBaseAntiguedad, programa.Tramos, antiguedad, meses);
        // Saldo proyectado (corte futuro): un periodo que aun no cierra de verdad no se persiste como cerrado,
        // para no congelar su devengo ni adelantar su cierre; se cierra cuando el corte real lo alcance.
        var hoy = reloj?.HoyCR() ?? corte;
        var aPersistir = corte > hoy
            ? calculados.Select(c => c.Cerrado && c.FechaFin is { } fin && fin >= hoy ? c with { Cerrado = false } : c).ToList()
            : calculados;
        var filas = await periodos.AsegurarAsync(inst, personaId, aPersistir, ct);
        var movs = await periodos.MovimientosPorPeriodoAsync(inst, personaId, ct);
        var porOrdinal = calculados.ToDictionary(c => c.AnioOrdinal);

        var lista = new List<SaldoPeriodo>(filas.Count);
        foreach (var f in filas.OrderBy(x => x.AnioOrdinal))
        {
            // Un periodo futuro (creado por una proyeccion) no aparece en el saldo de una fecha anterior, salvo que ya tenga consumo.
            if (!f.Cerrado && !porOrdinal.ContainsKey(f.AnioOrdinal) && !movs.ContainsKey(f.Id)) continue;
            // El periodo en curso toma el devengo proporcional al corte (el de la fila puede estar desfasado).
            var devengado = !f.Cerrado
                ? (porOrdinal.TryGetValue(f.AnioOrdinal, out var c) ? c.Devengado : 0m)
                : f.Devengado;
            var (consumido, reintegrado) = movs.TryGetValue(f.Id, out var m) ? m : (0m, 0m);
            lista.Add(new SaldoPeriodo(f.AnioOrdinal, f.FechaInicio, f.FechaFin, f.Cerrado,
                devengado, consumido, reintegrado, devengado - consumido + reintegrado, f.Id));
        }
        return new SaldoVacaciones(lista, lista.Sum(p => p.Disponible), true);
    }
}
