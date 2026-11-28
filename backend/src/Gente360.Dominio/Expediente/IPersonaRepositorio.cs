namespace Gente360.Dominio.Expediente;

public sealed record FiltroPersonas(string? Texto, EstadoPersona? Estado, long? UnidadId, int Pagina, int Tamano);

public sealed record PaginaPersonas(IReadOnlyList<Persona> Items, int Total, int Pagina, int Tamano);

public enum ResultadoAlta { Creada, Reabierta, Duplicada }

public interface IPersonaRepositorio
{
    /// <summary>Directorio de la institucion indicada (ademas de RLS), con busqueda parametrizada y paginacion.</summary>
    Task<PaginaPersonas> BuscarAsync(long institucionId, FiltroPersonas filtro, CancellationToken ct = default);

    Task<Persona?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);

    /// <summary>
    /// Alta. Si la identificacion ya existe en la institucion: Pasivo -> reabre el mismo expediente
    /// (Activo, datos actualizados, mismo Id); Activo/Preingreso -> Duplicada (sin cambios).
    /// Alta y bitacora en la misma transaccion.
    /// </summary>
    Task<(ResultadoAlta Resultado, Persona? Persona)> AltaOReingresoAsync(
        long institucionId, long? usuarioId, Persona datos, CancellationToken ct = default);
}
