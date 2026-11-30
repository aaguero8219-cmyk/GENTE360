namespace Gente360.Dominio.Vacaciones;

public sealed record SaldoVacaciones(decimal Devengado, int Reservado, decimal Disponible, bool TienePrograma);
