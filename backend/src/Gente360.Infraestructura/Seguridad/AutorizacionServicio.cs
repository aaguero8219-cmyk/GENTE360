using Gente360.Dominio.Seguridad;

namespace Gente360.Infraestructura.Seguridad;

public sealed class AutorizacionServicio : IAutorizacion
{
    public bool Puede(Usuario usuario, string recurso, string accion, long? institucionId = null)
    {
        if (!usuario.Activo) return false;

        // Recursos reservados (planilla): SIN bypass de plataforma ni de administracion. Va antes de ambos bypass.
        if (RecursosReservados.Es(recurso)) return PuedeReservado(usuario, recurso, accion, institucionId);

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

    /// <summary>
    /// Reservado: permiso explicito en un rol activo de su institucion (EsAdmin no cuenta) Y confirmacion de custodia
    /// vigente (Confirmado) para el mismo recurso.accion en su institucion. Plataforma (sin institucion): nunca.
    /// Falla cerrada: si AccesosReservados no se cargo, la lista esta vacia y se deniega.
    /// Clave temporal (DebeCambiarClave): nunca. Quien administra la conoce (alta o restablecimiento); el servidor lo hace
    /// cumplir aqui, sin depender del claim debe_cambiar_clave ni del gate del front.
    /// Custodia vigente del MISMO recurso en su institucion: nunca (defensa en profundidad: aunque una carrera entre una
    /// confirmacion y la designacion dejara una fila Confirmado, quien custodia no accede). Requiere CustodiasAcceso
    /// cargado (ConsultasAutorizacion.IncluirAutorizacion); si no se cargo (null) se deniega: falla cerrada.
    /// </summary>
    internal static bool PuedeReservado(Usuario u, string recurso, string accion, long? institucionId)
    {
        if (u.InstitucionId is not { } inst || (institucionId ?? inst) != inst) return false;
        if (u.DebeCambiarClave) return false;
        if (u.CustodiasAcceso is not { } custodias || custodias.Any(c => c.InstitucionId == inst && c.Recurso == recurso && c.RetiradoEn == null)) return false;
        var enRol = u.Roles.Select(r => r.Rol)
            .Where(r => r.InstitucionId == inst && r.Activo)
            .Any(r => r.Permisos.Any(p => p.Permiso.Recurso == recurso && p.Permiso.Accion == accion));
        return enRol && u.AccesosReservados.Any(a => a.InstitucionId == inst
            && a.Estado == EstadoAccesoReservado.Confirmado && a.Recurso == recurso && a.Accion == accion);
    }
}
