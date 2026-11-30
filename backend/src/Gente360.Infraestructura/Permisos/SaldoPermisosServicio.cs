using Gente360.Dominio.Permisos;

namespace Gente360.Infraestructura.Permisos;

public sealed class SaldoPermisosServicio(
    ITipoPermisoRepositorio tipos,
    ISolicitudPermisoRepositorio solicitudes) : ISaldoPermisosServicio
{
    public async Task<SaldoPermiso> CalcularAsync(long inst, long personaId, long tipoPermisoId, int anio, CancellationToken ct = default)
    {
        var tipo = await tipos.ObtenerAsync(inst, tipoPermisoId, ct)
            ?? throw new InvalidOperationException("El tipo de permiso no existe.");
        var consumido = await solicitudes.ConsumoAnualAsync(inst, personaId, tipoPermisoId, anio, ct);
        return tipo.TopeAnual is { } tope
            ? new SaldoPermiso(tope, consumido, tope - consumido, tipo.UnidadMedida, true)
            : new SaldoPermiso(null, consumido, null, tipo.UnidadMedida, false);
    }
}
