namespace Gente360.Dominio.Seguridad;

/// <summary>Regla pura de segregacion de funciones (SoD): quien registra no puede aprobar lo mismo.</summary>
public interface ISegregacionFunciones
{
    /// <summary>True si registrador y aprobador son el mismo actor (la aprobacion debe rechazarse).</summary>
    bool MismoActor(long registradorId, long aprobadorId);
}
