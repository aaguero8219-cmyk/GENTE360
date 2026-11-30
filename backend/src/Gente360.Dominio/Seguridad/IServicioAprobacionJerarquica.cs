using Gente360.Dominio.Expediente;

namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Motor de aprobacion jerarquica compartido (extraido de Vacaciones). Resuelve la autoridad de un actor
/// sobre la solicitud de una persona a partir de las designaciones aprobador-unidad, el organigrama y el
/// respaldo central. El permiso central entra como parametro (p. ej. "vacaciones" o "permisos", accion "aprobar").
/// Sin dependencia de HttpContext: las dependencias se inyectan por constructor.
/// </summary>
public interface IServicioAprobacionJerarquica
{
    /// <summary>
    /// Puede el actor resolver la solicitud de esta persona? (1) aprobador designado de la unidad de la persona
    /// o de un ancestro (no depende de la poblacion); o (2) respaldo central: recursoCentral.aprobar Y la persona
    /// dentro de su alcance de poblacion.
    /// </summary>
    Task<bool> EsElegibleAsync(Usuario actor, long inst, Persona persona, string recursoCentral, CancellationToken ct);

    /// <summary>Unidades cuyas solicitudes el actor ve como aprobador designado: cada unidad designada y todos sus descendientes.</summary>
    Task<IReadOnlyCollection<long>> UnidadesAprobablesAsync(Usuario actor, long inst, CancellationToken ct);
}
