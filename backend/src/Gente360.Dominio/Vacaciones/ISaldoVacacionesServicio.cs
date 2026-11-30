namespace Gente360.Dominio.Vacaciones;

public interface ISaldoVacacionesServicio
{
    Task<SaldoVacaciones> CalcularAsync(long inst, long personaId, DateOnly corte, CancellationToken ct = default);
}
