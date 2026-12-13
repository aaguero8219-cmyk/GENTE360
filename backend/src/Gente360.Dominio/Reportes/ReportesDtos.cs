namespace Gente360.Dominio.Reportes;

// Comunes
public sealed record ConteoEtiqueta(string Etiqueta, int Cantidad);
public sealed record ConteoUnidad(long? UnidadId, string Unidad, int Cantidad);

// Dotacion
public sealed record DotacionReporte(
    int TotalActivos, int TotalPasivos, int TotalPreingreso,
    IReadOnlyList<ConteoEtiqueta> PorEstado,
    IReadOnlyList<ConteoUnidad> PorUnidad,
    IReadOnlyList<ConteoEtiqueta> PorCondicion);
public sealed record DotacionFila(
    string Identificacion, string Nombre, string Unidad, string Estado,
    string Condicion, DateOnly FechaIngreso, int AntiguedadAnios, int AntiguedadMeses);

// Vacaciones (devengado vs consumido)
public sealed record VacacionesUnidad(
    long? UnidadId, string Unidad,
    decimal Devengado, decimal Reservado, decimal Disponible, decimal Consumido);
public sealed record VacacionesReporte(
    decimal TotalDevengado, decimal TotalReservado, decimal TotalDisponible, decimal TotalConsumido,
    IReadOnlyList<VacacionesUnidad> PorUnidad);
public sealed record VacacionesFila(
    string Identificacion, string Nombre, string Unidad, string Programa,
    decimal Devengado, decimal Reservado, decimal Disponible, decimal Consumido);

// Permisos (del anio)
public sealed record PermisosTipo(
    long TipoId, string Tipo, string UnidadMedida /* "Dias" | "Horas" */,
    decimal Cantidad, int Solicitudes);
public sealed record PermisosReporte(
    IReadOnlyList<PermisosTipo> PorTipo,
    IReadOnlyList<ConteoEtiqueta> PorEstado);
public sealed record PermisosFila(
    string Identificacion, string Nombre, string Tipo,
    string Periodo /* fechas o rango horario ya formateado */,
    decimal Cantidad, string UnidadMedida, string Estado);

// Incapacidades (del anio)
public sealed record IncapacidadesGrupo(
    long TipoId, string Tipo, string Emisora /* "CCSS" | "INS" */, int Cantidad, int Dias);
public sealed record IncapacidadesReporte(IReadOnlyList<IncapacidadesGrupo> PorTipo);
public sealed record IncapacidadesFila(
    string Identificacion, string Nombre, string Tipo, string Emisora,
    DateOnly FechaInicio, DateOnly FechaFin, int Dias, string Boleta, string Estado);

// Atestados (pendientes de verificacion)
public sealed record AtestadosReporte(
    IReadOnlyList<ConteoEtiqueta> PorEstado, int TotalPendientes);
public sealed record AtestadosFila(
    string Identificacion, string Nombre, string Tipo, string Estado);
