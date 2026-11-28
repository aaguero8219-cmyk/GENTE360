using Gente360.Dominio.Seguridad;

namespace Gente360.Infraestructura.Seguridad;

public sealed class SegregacionFunciones : ISegregacionFunciones
{
    public bool MismoActor(long registradorId, long aprobadorId) => registradorId == aprobadorId;
}
