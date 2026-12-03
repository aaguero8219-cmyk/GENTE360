namespace Gente360.Dominio.Notificaciones;

/// <summary>Regla que resuelve a quienes va dirigida una notificacion.</summary>
public abstract record ReglaDestino
{
    public sealed record Solicitante() : ReglaDestino;
    public sealed record AprobadorActual() : ReglaDestino;
    public sealed record JefaturaUnidad() : ReglaDestino;
    public sealed record RolConPermiso(string Recurso, string Accion) : ReglaDestino;
    /// <summary>La persona sujeto, resuelta desde el PersonaId de la entidad.</summary>
    public sealed record PersonaDeLaEntidad() : ReglaDestino;
}
