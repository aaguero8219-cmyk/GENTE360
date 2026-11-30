using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class SaldoVacacionesServicio(
    IPersonaRepositorio personas,
    IPeriodoNoComputableRepositorio periodos,
    IProgramaVacacionesRepositorio programas,
    ISolicitudVacacionesRepositorio solicitudes) : ISaldoVacacionesServicio
{
    public async Task<SaldoVacaciones> CalcularAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default)
    {
        var reservado = await solicitudes.ReservadoAsync(inst, personaId, ct);
        var persona = await personas.ObtenerAsync(inst, personaId, ct);
        if (persona?.ProgramaVacacionesId is not { } programaId) return new SaldoVacaciones(0m, reservado, 0m, false);
        var programa = await programas.ObtenerAsync(inst, programaId, ct);
        if (programa is null) return new SaldoVacaciones(0m, reservado, 0m, false);
        var antiguedad = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, await periodos.ListarAsync(inst, personaId, ct));
        var devengado = CalculadoraDevengo.Devengado(programa.Tramos, antiguedad);
        return new SaldoVacaciones(devengado, reservado, devengado - reservado, true);
    }
}
