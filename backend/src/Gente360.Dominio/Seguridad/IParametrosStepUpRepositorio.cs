namespace Gente360.Dominio.Seguridad;

public interface IParametrosStepUpRepositorio
{
    /// <summary>La fila de la institucion o, si no existe, una instancia con Modo=Clave (sin persistir).</summary>
    Task<ParametrosStepUp> ObtenerOEfimeroAsync(long inst, CancellationToken ct = default);
    /// <summary>Upsert: una sola fila por institucion, auditado en bitacora.</summary>
    Task GuardarAsync(long inst, ParametrosStepUp p, long usuarioId, CancellationToken ct = default);
}
