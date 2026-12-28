namespace Gente360.Dominio.ManualPuestos;

public interface IResolutorAprobadorManual
{
    /// <summary>
    /// Persona aprobadora efectiva del Manual de Puestos: la configurada; si no esta activa o es el propio redactor,
    /// su jefatura directa por organigrama. Null si no hay aprobador (hueco explicito).
    /// </summary>
    Task<long?> ResolverAsync(long inst, long? redactorPersonaId, DateOnly fecha, CancellationToken ct);
}
