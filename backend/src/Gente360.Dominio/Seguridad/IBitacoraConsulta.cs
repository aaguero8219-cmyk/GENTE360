namespace Gente360.Dominio.Seguridad;

public sealed record BitacoraFiltro(int Pagina, int Tamano, DateTimeOffset? Desde, DateTimeOffset? Hasta, string? Entidad);

public sealed record BitacoraItem(
    long? UsuarioId, string Accion, string Entidad, string? EntidadId, string? ValorAnterior, string? ValorNuevo,
    DateTimeOffset Fecha);

public sealed record BitacoraPagina(IReadOnlyList<BitacoraItem> Items, int Total);

/// <summary>Consulta de solo lectura de la bitacora de la institucion indicada (null = filas de plataforma).</summary>
public interface IBitacoraConsulta
{
    Task<BitacoraPagina> Listar(long? institucionId, BitacoraFiltro filtro, CancellationToken ct = default);
}
