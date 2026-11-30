namespace Gente360.Dominio.Permisos;

public interface ISaldoPermisosServicio
{
    Task<SaldoPermiso> CalcularAsync(long inst, long personaId, long tipoPermisoId, int anio, CancellationToken ct = default);
}
