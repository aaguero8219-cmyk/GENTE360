using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class SaldoVacacionesServicio(
    IPersonaRepositorio personas,
    IPeriodoNoComputableRepositorio noComputables,
    IProgramaVacacionesRepositorio programas,
    IPeriodoVacacionesRepositorio periodos) : ISaldoVacacionesServicio
{
    public async Task<SaldoVacaciones> CalcularAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default)
    {
        var persona = await personas.ObtenerAsync(inst, personaId, ct);
        if (persona?.ProgramaVacacionesId is not { } programaId) return new SaldoVacaciones([], 0m, false);
        var programa = await programas.ObtenerAsync(inst, programaId, ct);
        if (programa is null) return new SaldoVacaciones([], 0m, false);

        var antiguedad = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, await noComputables.ListarAsync(inst, personaId, ct));
        var calculados = MaterializadorPeriodos.Materializar(persona.FechaBaseAntiguedad, programa.Tramos, antiguedad);
        var filas = await periodos.AsegurarAsync(inst, personaId, calculados, ct);
        var movs = await periodos.MovimientosPorPeriodoAsync(inst, personaId, ct);
        var porOrdinal = calculados.ToDictionary(c => c.AnioOrdinal);

        var lista = new List<SaldoPeriodo>(filas.Count);
        foreach (var f in filas.OrderBy(x => x.AnioOrdinal))
        {
            // El periodo en curso toma el devengo proporcional al corte (el de la fila puede estar desfasado).
            var devengado = !f.Cerrado && porOrdinal.TryGetValue(f.AnioOrdinal, out var c) ? c.Devengado : f.Devengado;
            var (consumido, reintegrado) = movs.TryGetValue(f.Id, out var m) ? m : (0m, 0m);
            lista.Add(new SaldoPeriodo(f.AnioOrdinal, f.FechaInicio, f.FechaFin, f.Cerrado,
                devengado, consumido, reintegrado, devengado - consumido + reintegrado));
        }
        return new SaldoVacaciones(lista, lista.Sum(p => p.Disponible), true);
    }
}
