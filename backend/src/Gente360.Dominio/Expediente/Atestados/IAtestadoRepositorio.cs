using Gente360.Dominio.Seguridad;

namespace Gente360.Dominio.Expediente.Atestados;

/// <summary>Fila de la bandeja de verificacion. Tipo en singular (grado, certificacion, capacitacion, experiencia, idioma).</summary>
public sealed record ItemBandeja(string Tipo, long Id, long PersonaId, string PersonaNombre, string Titulo,
    string Estado, long? EnRevisionPor, DateTimeOffset FechaCreacion);

public sealed record AtestadosPersona(
    IReadOnlyList<GradoAcademico> Grados, IReadOnlyList<Certificacion> Certificaciones,
    IReadOnlyList<Capacitacion> Capacitaciones, IReadOnlyList<ExperienciaLaboral> Experiencias, IReadOnlyList<Idioma> Idiomas);

public enum ResultadoAtestado { Creado, PersonaInexistente, CatalogoInvalido }

public interface IAtestadoRepositorio
{
    /// <summary>Alta en estado Pendiente + bitacora. Persona inexistente en la institucion o ids de catalogo (grado) inexistentes se reportan sin escribir.</summary>
    Task<ResultadoAtestado> AgregarAsync<T>(long institucionId, long? usuarioId, T atestado, CancellationToken ct = default) where T : Atestado;

    /// <summary>Atestado con seguimiento (para transiciones) por tipo plural; null si el tipo es desconocido o no existe en la institucion.</summary>
    Task<Atestado?> ObtenerAsync(long institucionId, string tipo, long id, CancellationToken ct = default);

    /// <summary>true si los ids de catalogo del grado existen (otros tipos: siempre true).</summary>
    Task<bool> CatalogoValidoAsync(Atestado atestado, CancellationToken ct = default);

    /// <summary>Persiste los cambios del atestado + una fila de bitacora, en una transaccion.</summary>
    Task ActualizarAsync(Atestado atestado, string accion, long? usuarioId, string? valorNuevo, CancellationToken ct = default);

    /// <summary>Bandeja de verificacion: atestados Pendiente/EnRevision de la institucion, de personas dentro del alcance, por fecha desc, paginada.</summary>
    Task<(IReadOnlyList<ItemBandeja> Items, int Total)> BandejaAsync(long institucionId, AlcanceVisible visible, int pagina, int tamano, CancellationToken ct = default);

    Task<AtestadosPersona> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);
}
