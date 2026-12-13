namespace Gente360.Dominio.Vacaciones;

public sealed record SaldoVacaciones(decimal Devengado, decimal Reservado, decimal Disponible, bool TienePrograma);
