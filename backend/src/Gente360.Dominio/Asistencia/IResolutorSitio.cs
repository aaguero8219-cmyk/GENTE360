namespace Gente360.Dominio.Asistencia;

public interface IResolutorSitio
{
    /// <summary>Sitio activo efectivo: override de persona vigente; si no, el de su unidad; si no, null.</summary>
    Task<SitioTrabajo?> SitioEfectivoAsync(long inst, long personaId, long? unidadId, DateOnly fecha, CancellationToken ct = default);
}
