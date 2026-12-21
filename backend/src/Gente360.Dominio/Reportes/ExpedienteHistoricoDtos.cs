namespace Gente360.Dominio.Reportes;

public sealed record DuracionHistorica(int Anios, int Meses, int Dias);

public sealed record NombramientoHistorico(
    string Puesto, string Clase, string? Especialidad, string? Unidad, string Jornada, string Condicion,
    string? NumeroAccionPersonal, DateOnly VigenciaDesde, DateOnly? VigenciaHasta, int Anios, int Meses, int Dias);

/// <summary>Misma forma que <c>IncapacidadesFila</c>; NO incluye diagnostico (dato confidencial).</summary>
public sealed record IncapacidadHistorica(
    string Tipo, string Emisora, DateOnly FechaInicio, DateOnly FechaFin, int Dias, string Boleta, string Estado);

public sealed record CursoReconocidoHistorico(
    string TipoAtestado, string Descripcion, string? Entidad, DateOnly? FechaReconocimiento, int? AnioReconocimiento,
    DateOnly? FechaVencimiento, string EstadoVerificacion);

public sealed record PeriodoVacacionesHistorico(
    int AnioOrdinal, DateOnly FechaInicio, DateOnly? FechaFin, decimal Devengado, decimal Consumido,
    decimal Reintegrado, decimal Disponible, bool Cerrado);

public sealed record ExpedienteHistorico(
    string Identificacion, string NombreCompleto, DateOnly Corte,
    IReadOnlyList<NombramientoHistorico> Nombramientos, DuracionHistorica DuracionTotal,
    IReadOnlyList<IncapacidadHistorica> Incapacidades,
    IReadOnlyList<CursoReconocidoHistorico> Cursos,
    IReadOnlyList<PeriodoVacacionesHistorico> Vacaciones, decimal TotalDisponibleVacaciones, bool TienePrograma);
