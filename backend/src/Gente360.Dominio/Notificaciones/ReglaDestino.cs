namespace Gente360.Dominio.Notificaciones;

/// <summary>Regla que resuelve a quienes va dirigida una notificacion.</summary>
public abstract record ReglaDestino
{
    public sealed record Solicitante() : ReglaDestino;
    public sealed record AprobadorActual() : ReglaDestino;
    /// <summary>
    /// TODOS los aprobadores de la cadena de la accion de personal (no solo el del nivel actual): cada paso
    /// materializado en <c>AprobacionAccion</c> de la solicitud referida. Usada al pedir la firma digital.
    /// </summary>
    public sealed record AprobadoresDeLaCadena() : ReglaDestino;
    /// <summary>Personas del nivel que sigue en la cadena de una solicitud de carrera (<c>AprobacionCarrera</c>).</summary>
    public sealed record AprobadorActualCarrera() : ReglaDestino;
    /// <summary>Quien hizo el estudio de la solicitud de carrera.</summary>
    public sealed record AnalistaCarrera() : ReglaDestino;
    public sealed record JefaturaUnidad() : ReglaDestino;
    public sealed record RolConPermiso(string Recurso, string Accion) : ReglaDestino;
    /// <summary>La persona sujeto, resuelta desde el PersonaId de la entidad.</summary>
    public sealed record PersonaDeLaEntidad() : ReglaDestino;
    /// <summary>Aprobador efectivo del Manual de Puestos (configurado; si inactivo o es el redactor, su jefatura directa), via <c>IResolutorAprobadorManual</c>.</summary>
    public sealed record AprobadorManualPuestos() : ReglaDestino;
}
