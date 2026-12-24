namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Resultado del calculo de asistencia de una persona en una fecha. Las horas efectivas son las que se usaron para
/// clasificar (marcas, o la correccion aprobada que las sustituye); los minutos solo se llenan cuando aplican.
/// </summary>
public sealed record ResultadoDia(
    DateOnly Fecha,
    EstadoDia Estado,
    TimeOnly? HoraEntradaEfectiva = null,
    TimeOnly? HoraSalidaEfectiva = null,
    int? MinutosTarde = null,
    int? MinutosSalidaTemprana = null,
    string? Cobertura = null,
    bool Justificado = false);
