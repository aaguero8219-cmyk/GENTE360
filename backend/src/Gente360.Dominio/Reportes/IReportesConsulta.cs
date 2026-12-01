namespace Gente360.Dominio.Reportes;

public interface IReportesConsulta
{
    Task<DotacionReporte> DotacionAsync(long inst, DateOnly corte, CancellationToken ct = default);
    Task<IReadOnlyList<DotacionFila>> DotacionDetalleAsync(long inst, DateOnly corte, CancellationToken ct = default);

    Task<VacacionesReporte> VacacionesAsync(long inst, DateOnly corte, CancellationToken ct = default);
    Task<IReadOnlyList<VacacionesFila>> VacacionesDetalleAsync(long inst, DateOnly corte, CancellationToken ct = default);

    Task<PermisosReporte> PermisosAsync(long inst, int anio, CancellationToken ct = default);
    Task<IReadOnlyList<PermisosFila>> PermisosDetalleAsync(long inst, int anio, CancellationToken ct = default);

    Task<IncapacidadesReporte> IncapacidadesAsync(long inst, int anio, CancellationToken ct = default);
    Task<IReadOnlyList<IncapacidadesFila>> IncapacidadesDetalleAsync(long inst, int anio, CancellationToken ct = default);

    Task<AtestadosReporte> AtestadosAsync(long inst, CancellationToken ct = default);
    Task<IReadOnlyList<AtestadosFila>> AtestadosDetalleAsync(long inst, CancellationToken ct = default);
}
