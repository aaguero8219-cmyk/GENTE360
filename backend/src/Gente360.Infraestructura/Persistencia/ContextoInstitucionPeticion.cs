using Gente360.Dominio.Instituciones;

namespace Gente360.Infraestructura.Persistencia;

/// <summary>Contexto de institucion POR PETICION (scoped). Lo llena el middleware de resolucion.</summary>
public sealed class ContextoInstitucionPeticion : IContextoInstitucion
{
    public long? InstitucionId { get; private set; }
    public void Establecer(long? institucionId) => InstitucionId = institucionId;
}
