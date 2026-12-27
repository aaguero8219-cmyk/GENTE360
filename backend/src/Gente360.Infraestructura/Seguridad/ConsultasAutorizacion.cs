using Gente360.Dominio.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Carga UNICA de lo que IAutorizacion y PermisosEfectivos necesitan de un usuario: roles con sus permisos, confirmaciones
/// de recursos reservados y custodias vigentes. Va en la misma consulta (un solo viaje a la base) y respeta la RLS del
/// contexto que la ejecuta. Todo lugar que cargue un usuario para autorizarlo o para emitir su token debe usarla: si
/// faltara AccesosReservados se deniega (falla cerrada); si faltara CustodiasAcceso queda en null y tambien se deniega
/// (falla cerrada, para que el olvido se note). Por eso no se arma a mano en cada endpoint.
/// </summary>
public static class ConsultasAutorizacion
{
    public static IQueryable<Usuario> IncluirAutorizacion(this IQueryable<Usuario> usuarios) =>
        usuarios
            .Include(u => u.Roles).ThenInclude(r => r.Rol).ThenInclude(r => r.Permisos).ThenInclude(p => p.Permiso)
            .Include(u => u.AccesosReservados)
            .Include(u => u.CustodiasAcceso!.Where(c => c.RetiradoEn == null));
}
