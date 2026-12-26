using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Solo inserta, en un DbContext corto PROPIO (no toca los cambios pendientes del llamador).
/// La fabrica debe crear contextos con el interceptor de institucion (mismo IContextoInstitucion).
/// La inmutabilidad la refuerza la BD (GRANT INSERT/SELECT, sin UPDATE/DELETE).
/// </summary>
public sealed class BitacoraServicio(
    IDbContextFactory<Gente360DbContext> fabrica, IContextoInstitucion institucion, IContextoUsuario usuario)
    : IBitacoraServicio
{
    public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null,
        CancellationToken ct = default) => Registrar(accion, entidad, entidadId, valorAnterior, null, ct);

    public async Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior, string? valorNuevo,
        CancellationToken ct = default)
    {
        await using var db = await fabrica.CreateDbContextAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucion.InstitucionId,
            UsuarioId = usuario.UsuarioId,
            Accion = accion,
            Entidad = entidad,
            EntidadId = entidadId,
            ValorAnterior = valorAnterior,
            ValorNuevo = valorNuevo,
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
