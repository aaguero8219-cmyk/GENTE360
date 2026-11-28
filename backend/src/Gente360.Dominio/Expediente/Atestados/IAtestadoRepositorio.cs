namespace Gente360.Dominio.Expediente.Atestados;

public sealed record AtestadosPersona(
    IReadOnlyList<GradoAcademico> Grados, IReadOnlyList<Certificacion> Certificaciones,
    IReadOnlyList<Capacitacion> Capacitaciones, IReadOnlyList<ExperienciaLaboral> Experiencias, IReadOnlyList<Idioma> Idiomas);

public enum ResultadoAtestado { Creado, PersonaInexistente, CatalogoInvalido }

public interface IAtestadoRepositorio
{
    /// <summary>Alta en estado Pendiente + bitacora. Persona inexistente en la institucion o ids de catalogo (grado) inexistentes se reportan sin escribir.</summary>
    Task<ResultadoAtestado> AgregarAsync<T>(long institucionId, long? usuarioId, T atestado, CancellationToken ct = default) where T : Atestado;

    Task<AtestadosPersona> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);
}
