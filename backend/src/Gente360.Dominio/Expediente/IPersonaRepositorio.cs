namespace Gente360.Dominio.Expediente;

public sealed record FiltroPersonas(string? Texto, EstadoPersona? Estado, long? UnidadId, int Pagina, int Tamano,
    IReadOnlyCollection<long>? UnidadesPermitidas = null);

public sealed record PaginaPersonas(IReadOnlyList<Persona> Items, int Total, int Pagina, int Tamano);

public enum ResultadoAlta { Creada, Reabierta, Duplicada, UnidadInvalida }

public interface IPersonaRepositorio
{
    /// <summary>Directorio de la institucion indicada (ademas de RLS), con busqueda parametrizada y paginacion.</summary>
    Task<PaginaPersonas> BuscarAsync(long institucionId, FiltroPersonas filtro, CancellationToken ct = default);

    Task<Persona?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);

    /// <summary>
    /// Alta. Si la identificacion ya existe en la institucion: Pasivo -> reabre el mismo expediente
    /// (Activo, datos actualizados, mismo Id); Activo/Preingreso -> Duplicada (sin cambios).
    /// Alta y bitacora en la misma transaccion. La reapertura es condicional (solo si sigue Pasivo): ante
    /// reaperturas concurrentes gana una y las demas devuelven Duplicada. La identificacion se normaliza
    /// (trim + mayusculas). <paramref name="fechaBaseAntiguedad"/> nula: en alta = FechaIngreso; en reingreso
    /// se conserva la existente. Unidad inexistente en la institucion -> UnidadInvalida.
    /// </summary>
    Task<(ResultadoAlta Resultado, Persona? Persona)> AltaOReingresoAsync(
        long institucionId, long? usuarioId, Persona datos, DateOnly? fechaBaseAntiguedad, CancellationToken ct = default);

    /// <summary>
    /// Autoservicio: actualiza SOLO Correo/Telefono/Direccion de la persona (nunca identidad ni datos laborales)
    /// y escribe la bitacora, en una transaccion.
    /// </summary>
    Task ActualizarContactoAsync(long institucionId, long personaId, string? correo, string? telefono, string? direccion,
        long usuarioId, CancellationToken ct = default);

    /// <summary>Aplica a la persona los cambios aprobados (campos no nulos) y escribe la bitacora, en una transaccion.</summary>
    Task ActualizarDatosAsync(long institucionId, long personaId, Gente360.Dominio.Expediente.Actualizaciones.CambiosDatos cambios,
        long actorId, CancellationToken ct = default);
}
