namespace Gente360.Dominio.Constancias;

/// <summary>
/// Modelo plano ya resuelto para el generador de PDF (sin dependencias de infraestructura).
/// <paramref name="SalarioBase"/> solo aplica a la constancia salarial; la antiguedad solo a la de tiempo laborado.
/// </summary>
public sealed record DatosConstancia(
    TipoConstancia Tipo,
    string InstitucionNombre,
    string PersonaNombreCompleto,
    string TipoIdentificacion,
    string NumeroIdentificacion,
    string? Puesto,
    string? Clase,
    string? Jornada,
    string? Condicion,
    string? Unidad,
    DateOnly FechaIngreso,
    decimal? SalarioBase,
    int? AntiguedadAnios,
    int? AntiguedadMeses,
    string Numero,
    string Codigo,
    DateOnly FechaEmision,
    string UrlVerificacion);
