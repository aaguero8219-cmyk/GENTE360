using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Solo inserta. La inmutabilidad la refuerza la BD (GRANT INSERT/SELECT, sin UPDATE/DELETE).</summary>
public sealed class BitacoraServicio(Gente360DbContext db, IContextoInstitucion institucion, IContextoUsuario usuario)
    : IBitacoraServicio
{
    public async Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null,
        CancellationToken ct = default)
    {
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucion.InstitucionId,
            UsuarioId = usuario.UsuarioId,
            Accion = accion,
            Entidad = entidad,
            EntidadId = entidadId,
            ValorAnterior = valorAnterior,
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
