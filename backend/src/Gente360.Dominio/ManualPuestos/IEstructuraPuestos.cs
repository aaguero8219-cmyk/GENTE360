namespace Gente360.Dominio.ManualPuestos;

/// <summary>Estado calculado de un puesto (plaza con clase) a una fecha de corte (spec Inc 30 §6.2).</summary>
public enum EstadoPuesto { VacanteEnPropiedad, VacanteInterina, Propiedad, Interino }

public record PersonaRef(long Id, string Nombre);

/// <summary>Plus vigente del puesto (resolución legal §6.5): solo identificación; nunca montos ni estructura.</summary>
public record PlusRef(long PlusId, string Codigo, string Nombre);

/// <summary>
/// Ausencia activa del titular. <c>Hasta</c> es el último día ausente (inclusivo; nulo = abierta). Motivo y observación pueden
/// ser datos de salud: los endpoints los devuelven solo a quien tiene plazas.gestionar y los anulan para los demás.
/// </summary>
public record AusenciaVista(long Id, DateOnly Desde, DateOnly? Hasta, string? Motivo, string? Observacion);

public record PuestoFila(long PlazaId, string Puesto, long? DependenciaId, string? Dependencia,
    long? UnidadId, string? Unidad, EstadoPuesto Estado, bool Congelada, PersonaRef? Titular,
    string? CondicionTitular, PersonaRef? PropietarioAusente, AusenciaVista? AusenciaActiva,
    IReadOnlyList<PlusRef> Pluses, bool ManualFinalizado = false);

public record EstructuraClase(IReadOnlyList<PuestoFila> Puestos, int PlazasSinClase);

public record TitularHistorico(long NombramientoId, PersonaRef Persona, DateOnly Desde, DateOnly? Hasta,
    string? NumeroAccionPersonal, bool Sustitucion, string Condicion, long? SolicitudId,
    string? TipoMovimiento, string? Observacion);

/// <summary>
/// Lectura de la estructura organizacional de una clase de puesto (spec Inc 30 §6.1, §6.2, §6.6, §12). Un puesto es una
/// plaza con clase; estado y titular se calculan de los nombramientos y ausencias, nada se almacena. Todas las consultas
/// filtran por institución además de la RLS.
/// </summary>
public interface IEstructuraPuestos
{
    /// <summary>Puestos (plazas Activas/Congeladas) de la clase al corte. Null = la clase no existe.</summary>
    Task<EstructuraClase?> PorClaseAsync(long inst, long claseId, DateOnly corte, CancellationToken ct = default);

    /// <summary>Un puesto al corte. Null = la plaza no existe, está eliminada o no tiene clase.</summary>
    Task<PuestoFila?> PuestoAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default);

    /// <summary>Todos los nombramientos de la plaza, del más reciente al más antiguo. Null = no existe o sin clase.</summary>
    Task<IReadOnlyList<TitularHistorico>?> TitularesAsync(long inst, long plazaId, CancellationToken ct = default);
}
