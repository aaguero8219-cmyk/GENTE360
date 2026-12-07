namespace Gente360.Dominio.Asistencia;

public enum TipoCobertura { Vacacion, Incapacidad, PermisoDia, PermisoHoras }

/// <summary>
/// Una cobertura de ausencia aprobada que incide en la asistencia. Las de dia completo (vacacion, incapacidad,
/// permiso de dia) justifican todo el dia; el permiso por horas trae franja (<see cref="HoraInicio"/>/<see cref="HoraFin"/>)
/// y solo recorta el borde del horario esperado.
/// </summary>
public sealed record Cobertura(
    TipoCobertura Tipo,
    DateOnly Desde,
    DateOnly Hasta,
    TimeOnly? HoraInicio = null,
    TimeOnly? HoraFin = null)
{
    public bool EsDiaCompleto => Tipo is TipoCobertura.Vacacion or TipoCobertura.Incapacidad or TipoCobertura.PermisoDia;
    public bool CubreFecha(DateOnly f) => f >= Desde && f <= Hasta;
}

/// <summary>Coberturas de una persona en un rango mas los feriados activos de la institucion en ese rango.</summary>
public sealed record CoberturasRango(IReadOnlyList<Cobertura> Coberturas, IReadOnlySet<DateOnly> Feriados);

/// <summary>
/// Lee (solo lectura) las coberturas de ausencia de los modulos existentes (vacaciones, incapacidades, permisos)
/// y los feriados, sin modificar su logica. Filtra por InstitucionId ademas de la RLS (doble barrera).
/// </summary>
public interface ICoberturasAsistencia
{
    Task<CoberturasRango> DePersonaEnRangoAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, CancellationToken ct = default);
}
