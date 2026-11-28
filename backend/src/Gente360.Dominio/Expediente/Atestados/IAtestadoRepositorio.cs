namespace Gente360.Dominio.Expediente.Atestados;

public sealed record AtestadosPersona(
    IReadOnlyList<GradoAcademico> Grados, IReadOnlyList<Certificacion> Certificaciones,
    IReadOnlyList<Capacitacion> Capacitaciones, IReadOnlyList<ExperienciaLaboral> Experiencias, IReadOnlyList<Idioma> Idiomas);

public interface IAtestadoRepositorio
{
    /// <summary>Alta en estado Pendiente + bitacora. Devuelve false si la persona no existe en la institucion.</summary>
    Task<bool> AgregarAsync<T>(long institucionId, long? usuarioId, T atestado, CancellationToken ct = default) where T : Atestado;

    Task<AtestadosPersona> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);
}
