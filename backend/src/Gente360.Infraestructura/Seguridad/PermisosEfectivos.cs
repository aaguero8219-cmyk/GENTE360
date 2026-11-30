using Gente360.Dominio.Seguridad;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Permisos efectivos de un usuario para la UI (claim "permisos" y GET /me/permisos). Solo informativo:
/// el servidor autoriza siempre por su cuenta (IAutorizacion). Requiere Roles.Rol.Permisos.Permiso cargados.
/// </summary>
public static class PermisosEfectivos
{
    /// <summary>Marcador de "todos los permisos" (admin con bypass); evita inflar el token.</summary>
    public const string Todos = "*";

    public static string[] De(Usuario usuario)
    {
        if (!usuario.Activo) return [];
        // Admin de plataforma: bypass global.
        if (usuario.InstitucionId is null) return [Todos];

        // Igual que AutorizacionServicio: solo cuentan los roles de su propia institucion.
        var roles = usuario.Roles.Select(r => r.Rol).Where(r => r.InstitucionId == usuario.InstitucionId && r.Activo).ToList();
        if (roles.Any(r => r.EsAdmin)) return [Todos];

        return roles.SelectMany(r => r.Permisos)
            .Select(p => $"{p.Permiso.Recurso}.{p.Permiso.Accion}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
