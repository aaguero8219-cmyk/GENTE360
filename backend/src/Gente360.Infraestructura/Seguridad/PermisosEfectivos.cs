using Gente360.Dominio.Seguridad;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Permisos efectivos de un usuario para la UI (claim "permisos" y GET /me/permisos). Solo informativo:
/// el servidor autoriza siempre por su cuenta (IAutorizacion). Requiere Roles.Rol.Permisos.Permiso y AccesosReservados cargados.
/// </summary>
public static class PermisosEfectivos
{
    /// <summary>Marcador de "todos los permisos" (admin con bypass); evita inflar el token. NO cubre los recursos reservados.</summary>
    public const string Todos = "*";

    public static string[] De(Usuario usuario)
    {
        if (!usuario.Activo) return [];
        // Admin de plataforma: bypass global (salvo reservados, que nunca alcanza).
        if (usuario.InstitucionId is null) return [Todos];

        // Igual que AutorizacionServicio: solo cuentan los roles de su propia institucion.
        var roles = usuario.Roles.Select(r => r.Rol).Where(r => r.InstitucionId == usuario.InstitucionId && r.Activo).ToList();

        // Reservados: misma regla que AutorizacionServicio.PuedeReservado (permiso en rol + confirmacion vigente y sin
        // clave temporal): mientras DebeCambiarClave no se lista ningun permiso reservado.
        var candidatos = roles.SelectMany(r => r.Permisos).Select(p => (p.Permiso.Recurso, p.Permiso.Accion)).Distinct().ToList();
        var reservados = candidatos
            .Where(p => RecursosReservados.Es(p.Recurso)
                && AutorizacionServicio.PuedeReservado(usuario, p.Recurso, p.Accion, usuario.InstitucionId))
            .Select(p => $"{p.Recurso}.{p.Accion}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        if (roles.Any(r => r.EsAdmin)) return [Todos, .. reservados];

        return candidatos.Where(p => !RecursosReservados.Es(p.Recurso))
            .Select(p => $"{p.Recurso}.{p.Accion}")
            .Concat(reservados)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
