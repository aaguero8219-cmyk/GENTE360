using Gente360.Dominio.Expediente;

namespace Gente360.Dominio.Plazas;

public enum ResultadoPlaza { Ok, NoEncontrada, NumeroDuplicado, ReglaInvalida, PlazaEliminada, RequiereVacante, UnidadInvalida, ClasificacionInvalida, JornadaInvalida }

public sealed record PlazaAltaDatos(string Numero, string Clase, string Jornada, long? UnidadId, Condicion Condicion, string? CategoriaSalarial, decimal? MontoBase, string? Partida, string Justificacion, DateOnly Fecha, ClasificacionPlaza? Clasificacion = null, long? JornadaId = null);

/// <summary>Clasificacion de puestos y codigo presupuestario de una plaza (todo opcional).</summary>
public sealed record ClasificacionPlaza(long? ClaseDePuestoId, long? EspecialidadId, long? CategoriaSalarialId, string? Programa, string? Subprograma, string? Actividad, string? Subpartida, string? FuenteFinanciamiento);

public sealed record PlazaDotacionUnidad(long? UnidadId, string Unidad, int Plazas, int Ocupadas, int Vacantes, int Congeladas, decimal MontoAutorizado, decimal MontoOcupado);

/// <summary>
/// Ocupante de la plaza al corte: el nombramiento ordinario si existe, si no el sustituto (Inc 30). Cuando el ordinario
/// (propietario ausente) y un sustituto coexisten, <paramref name="Sustituto"/> trae al sustituto; si no, es null.
/// </summary>
public sealed record PlazaOcupante(long PersonaId, string PersonaNombre, DateOnly VigenciaDesde, DateOnly? VigenciaHasta,
    PlazaOcupante? Sustituto = null);

/// <summary>Filtro de listado de plazas. Ocupacion: "ocupada" / "vacante" (null = sin filtro).</summary>
public sealed record FiltroPlazas(string? Numero, string? Clase, long? UnidadId, EstadoPlaza? Estado, string? Ocupacion, int Pagina, int Tamano);

/// <summary>Fila de listado: la plaza mas su ocupante vigente al corte (null si esta vacante).</summary>
public sealed record PlazaFila(
    long Id, string Numero, string Clase, string Jornada, long? UnidadId, Condicion Condicion,
    string? CategoriaSalarial, decimal? MontoBase, string? Partida, EstadoPlaza Estado, PlazaOcupante? Ocupante);

public sealed record PlazaPagina(IReadOnlyList<PlazaFila> Items, int Total);

public sealed record PlazaDetalle(Plaza Plaza, PlazaOcupante? Ocupante, IReadOnlyList<MovimientoPlaza> Movimientos);

/// <summary>
/// Repositorio transaccional de plazas presupuestadas. REGLA: toda consulta filtra explicitamente por
/// <c>InstitucionId == inst</c> ademas de la RLS (doble barrera multi-institucion). Cada escritura muta la
/// plaza, inserta un <see cref="MovimientoPlaza"/> (snapshot) y una bitacora en UNA transaccion.
/// </summary>
public interface IPlazaRepositorio
{
    Task<(ResultadoPlaza, Plaza?)> CrearAsync(long inst, long? usuarioId, PlazaAltaDatos datos, CancellationToken ct = default);
    Task<ResultadoPlaza> TrasladarAsync(long inst, long? usuarioId, long plazaId, long? unidadId, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<ResultadoPlaza> ReclasificarAsync(long inst, long? usuarioId, long plazaId, string clase, string jornada, Condicion condicion, string justificacion, DateOnly fecha, ClasificacionPlaza? clasificacion = null, CancellationToken ct = default, long? jornadaId = null);
    Task<ResultadoPlaza> CambiarPresupuestoAsync(long inst, long? usuarioId, long plazaId, string? categoria, decimal? monto, string? partida, string justificacion, DateOnly fecha, ClasificacionPlaza? clasificacion = null, CancellationToken ct = default);
    Task<ResultadoPlaza> CongelarAsync(long inst, long? usuarioId, long plazaId, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<ResultadoPlaza> ReactivarAsync(long inst, long? usuarioId, long plazaId, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<ResultadoPlaza> EliminarAsync(long inst, long? usuarioId, long plazaId, string justificacion, DateOnly fecha, CancellationToken ct = default);
    Task<PlazaPagina> ListarAsync(long inst, FiltroPlazas filtro, DateOnly corte, CancellationToken ct = default);
    Task<PlazaDetalle?> DetalleAsync(long inst, long plazaId, DateOnly corte, CancellationToken ct = default);
    Task<IReadOnlyList<PlazaDotacionUnidad>> DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default);
}
