namespace Gente360.Dominio.Instituciones;

/// <summary>
/// Institucion (tenant) de la peticion actual. Null = administrador de plataforma (sin institucion).
/// </summary>
public interface IContextoInstitucion
{
    long? InstitucionId { get; }
}
