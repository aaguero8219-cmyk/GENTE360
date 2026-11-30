using Gente360.Dominio.Seguridad;

namespace Gente360.Infraestructura.Seguridad;

public sealed class AutorizacionServicio : IAutorizacion
{
    public bool Puede(Usuario usuario, string recurso, string accion, long? institucionId = null)
    {
        if (!usuario.Activo) return false;

        // Admin de plataforma (sin institucion): bypass global.
        if (usuario.InstitucionId is null) return true;

        // Un usuario de institucion nunca opera sobre otra institucion.
        var objetivo = institucionId ?? usuario.InstitucionId;
        if (objetivo != usuario.InstitucionId) return false;

        // Solo cuentan los roles de su propia institucion.
        var roles = usuario.Roles.Select(r => r.Rol).Where(r => r.InstitucionId == usuario.InstitucionId && r.Activo);
        return roles.Any(r => r.EsAdmin
            || r.Permisos.Any(p => p.Permiso.Recurso == recurso && p.Permiso.Accion == accion));
    }
}
