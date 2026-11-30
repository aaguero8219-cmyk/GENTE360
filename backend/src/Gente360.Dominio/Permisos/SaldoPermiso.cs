namespace Gente360.Dominio.Permisos;

public sealed record SaldoPermiso(
    decimal? Tope, decimal Consumido, decimal? Disponible, UnidadMedidaPermiso Unidad, bool TieneTope);
