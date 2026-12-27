using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>
/// Custodia de accesos reservados. Reglas: quien confirma es custodia VIGENTE del mismo recurso en la misma institucion y
/// se revalida como apta en cada operacion (sin rol EsAdmin, sin roles.editar ni usuarios.editar: quien asigna nunca
/// confirma); nadie confirma su propio acceso; solo se confirma lo que un rol activo otorga. confirmado_por y
/// designado_por no tienen FK: este servicio es quien garantiza que sean usuarios de la institucion.
/// No abre transacciones: cada escritura es un SaveChanges/ExecuteX y la bitacora va despues (otra conexion).
/// La bitacora nunca lleva montos, cuentas ni datos judiciales: solo recurso, accion, estado y motivo.
/// </summary>
public sealed class CustodiaAccesos(Gente360DbContext db, IBitacoraServicio bitacora) : ICustodiaAccesos
{
    public async Task<bool> EsCustodioAsync(long inst, long usuarioId, string recurso, CancellationToken ct) =>
        await db.CustodiosAcceso.AsNoTracking().AnyAsync(c => c.InstitucionId == inst && c.UsuarioId == usuarioId
            && c.Recurso == recurso && c.RetiradoEn == null, ct)
        && await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo, ct);

    public async Task<string?> ValidarCandidatoAsync(long inst, long usuarioId, CancellationToken ct)
    {
        if (!await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo, ct))
            return "El usuario no existe o no est\u00e1 activo en la instituci\u00f3n.";

        // Estricto: cuenta cualquier rol asignado, activo o no (un rol inactivo se puede reactivar sin pasar por aqui).
        var roles = db.UsuarioRoles.AsNoTracking().Where(ur => ur.UsuarioId == usuarioId);
        if (await roles.AnyAsync(ur => ur.Rol.EsAdmin, ct))
            return "Tiene un rol de administraci\u00f3n.";
        if (await roles.AnyAsync(ur => ur.Rol.Permisos.Any(p =>
                (p.Permiso.Recurso == "roles" && p.Permiso.Accion == "editar")
                || (p.Permiso.Recurso == "usuarios" && p.Permiso.Accion == "editar")), ct))
            return "Puede editar roles o usuarios: quien asigna accesos no puede confirmarlos.";
        // Quien custodia un recurso reservado nunca lo recibe: ni ella misma ni la otra custodia podrian confirmarlo sin conflicto.
        // El motivo nombra el recurso reservado encontrado (orden estable si hubiera varios).
        var reservados = RecursosReservados.Todos();
        var recurso = await roles.SelectMany(ur => ur.Rol.Permisos)
            .Where(p => reservados.Contains(p.Permiso.Recurso))
            .Select(p => p.Permiso.Recurso).OrderBy(r => r).FirstOrDefaultAsync(ct);
        return recurso is null ? null : $"Tiene un rol con acceso a {recurso}: quien custodia no puede recibir ese acceso.";
    }

    public async Task<string?> RecursoCustodiadoEnRolesAsync(long inst, long usuarioId, IReadOnlyCollection<long> rolIds,
        CancellationToken ct)
    {
        if (rolIds.Count == 0) return null;
        var ids = rolIds.ToArray();
        var reservados = RecursosReservados.Todos();
        // Recursos reservados que otorgan los roles (de la institucion), activos o no: un rol inactivo se puede reactivar.
        var otorgados = db.RolPermisos.AsNoTracking()
            .Where(rp => ids.Contains(rp.RolId) && rp.Rol!.InstitucionId == inst && reservados.Contains(rp.Permiso.Recurso))
            .Select(rp => rp.Permiso.Recurso);
        return await db.CustodiosAcceso.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.UsuarioId == usuarioId && c.RetiradoEn == null && otorgados.Contains(c.Recurso))
            .Select(c => c.Recurso).OrderBy(r => r).FirstOrDefaultAsync(ct);
    }

    public async Task<string?> RecursoCustodiadoPorTitularesAsync(long inst, long rolId, IReadOnlyCollection<long> permisoIds,
        CancellationToken ct)
    {
        if (permisoIds.Count == 0) return null;
        var ids = permisoIds.ToArray();
        var reservados = RecursosReservados.Todos();
        var recursos = db.Permisos.AsNoTracking()
            .Where(p => ids.Contains(p.Id) && reservados.Contains(p.Recurso))
            .Select(p => p.Recurso);
        return await db.CustodiosAcceso.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.RetiradoEn == null && recursos.Contains(c.Recurso)
                && db.UsuarioRoles.Any(ur => ur.UsuarioId == c.UsuarioId && ur.RolId == rolId && ur.InstitucionId == inst))
            .Select(c => c.Recurso).OrderBy(r => r).FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<AccesoPorConfirmar>> PendientesAsync(long inst, string recurso, CancellationToken ct)
    {
        var otorgados = await (
            from ur in db.UsuarioRoles.AsNoTracking()
            where ur.InstitucionId == inst && ur.Rol.InstitucionId == inst && ur.Rol.Activo
                && ur.Usuario!.InstitucionId == inst && ur.Usuario.Activo
            from rp in ur.Rol.Permisos
            where rp.Permiso.Recurso == recurso
            select new { ur.UsuarioId, ur.Usuario!.Nombre, ur.Usuario.Correo, rp.Permiso.Accion, Rol = ur.Rol.Nombre })
            .ToListAsync(ct);

        var confirmados = (await db.AccesosReservados.AsNoTracking()
                .Where(a => a.InstitucionId == inst && a.Recurso == recurso && a.Estado == EstadoAccesoReservado.Confirmado)
                .Select(a => new { a.UsuarioId, a.Accion })
                .ToListAsync(ct))
            .Select(a => (a.UsuarioId, a.Accion)).ToHashSet();

        // Quien custodia el recurso no puede recibirlo: no aparece como "por confirmar".
        var custodios = (await db.CustodiosAcceso.AsNoTracking()
                .Where(c => c.InstitucionId == inst && c.Recurso == recurso && c.RetiradoEn == null)
                .Select(c => c.UsuarioId).ToListAsync(ct))
            .ToHashSet();

        return otorgados
            .Where(o => !confirmados.Contains((o.UsuarioId, o.Accion)) && !custodios.Contains(o.UsuarioId))
            .GroupBy(o => (o.UsuarioId, o.Accion))
            .Select(g => new AccesoPorConfirmar(g.Key.UsuarioId, g.First().Nombre, g.First().Correo, recurso, g.Key.Accion,
                string.Join(", ", g.Select(x => x.Rol).Distinct().Order(StringComparer.Ordinal))))
            .OrderBy(p => p.Nombre, StringComparer.Ordinal).ThenBy(p => p.UsuarioId).ThenBy(p => p.Accion, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<AccesoRegistrado>> RegistradosAsync(long inst, string recurso, CancellationToken ct)
    {
        var filas = await (
            from a in db.AccesosReservados.AsNoTracking()
            join u in db.Usuarios.AsNoTracking() on a.UsuarioId equals u.Id
            where a.InstitucionId == inst && a.Recurso == recurso && u.InstitucionId == inst
            orderby u.Nombre, a.UsuarioId, a.Accion
            select new AccesoRegistrado(a.UsuarioId, u.Nombre, u.Correo, a.Recurso, a.Accion, a.Estado, a.ConfirmadoPor,
                a.ConfirmadoEn, a.MotivoSuspension))
            .ToListAsync(ct);
        return filas;
    }

    public async Task<ResultadoConfirmacion> ConfirmarAsync(long inst, long custodioId, long usuarioId, string recurso, string accion,
        CancellationToken ct)
    {
        if (custodioId == usuarioId) return ResultadoConfirmacion.EsPropio;
        if (!RecursosReservados.Es(recurso)
            || !await EsCustodioAsync(inst, custodioId, recurso, ct)
            || await ValidarCandidatoAsync(inst, custodioId, ct) is not null)
            return ResultadoConfirmacion.NoEsCustodio;

        // Usuario de OTRA institucion: mismo resultado que inexistente (no revela su existencia).
        if (!await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo, ct))
            return ResultadoConfirmacion.UsuarioInactivo;
        // La persona destino custodia este mismo recurso: nunca lo recibe (no se crea ni se reactiva la fila).
        if (await db.CustodiosAcceso.AsNoTracking().AnyAsync(c => c.InstitucionId == inst && c.UsuarioId == usuarioId
                && c.Recurso == recurso && c.RetiradoEn == null, ct))
            return ResultadoConfirmacion.DestinoEsCustodio;
        if (!await OtorgadoPorRolAsync(inst, usuarioId, recurso, accion, ct))
            return ResultadoConfirmacion.SinPermisoEnRol;

        EstadoAccesoReservado? anterior;
        try
        {
            anterior = await GuardarConfirmacionAsync(inst, custodioId, usuarioId, recurso, accion, ct);
        }
        catch (DbUpdateException)
        {
            // Carrera con otra confirmacion simultanea (indice unico): se reintenta una vez sobre la fila ya existente.
            db.ChangeTracker.Clear();
            anterior = await GuardarConfirmacionAsync(inst, custodioId, usuarioId, recurso, accion, ct);
        }

        await bitacora.Registrar("acceso_reservado_confirmado", "usuario", usuarioId.ToString(),
            JsonSerializer.Serialize(new { recurso, accion, estadoAnterior = anterior?.ToString() }), ct);
        return ResultadoConfirmacion.Confirmado;
    }

    /// <summary>Inserta o reactiva la fila unica (institucion, usuario, recurso, accion). Devuelve el estado anterior (null = nueva).</summary>
    private async Task<EstadoAccesoReservado?> GuardarConfirmacionAsync(long inst, long custodioId, long usuarioId, string recurso,
        string accion, CancellationToken ct)
    {
        var fila = await db.AccesosReservados.FirstOrDefaultAsync(a => a.InstitucionId == inst && a.UsuarioId == usuarioId
            && a.Recurso == recurso && a.Accion == accion, ct);
        EstadoAccesoReservado? anterior = fila?.Estado;
        if (fila is null)
        {
            fila = new AccesoReservado { InstitucionId = inst, UsuarioId = usuarioId, Recurso = recurso, Accion = accion };
            db.AccesosReservados.Add(fila);
        }
        fila.Estado = EstadoAccesoReservado.Confirmado;
        fila.ConfirmadoPor = custodioId;
        fila.ConfirmadoEn = DateTimeOffset.UtcNow;
        fila.MotivoSuspension = null;
        await db.SaveChangesAsync(ct);
        return anterior;
    }

    private Task<bool> OtorgadoPorRolAsync(long inst, long usuarioId, string recurso, string accion, CancellationToken ct) =>
        db.UsuarioRoles.AsNoTracking().AnyAsync(ur => ur.UsuarioId == usuarioId && ur.InstitucionId == inst
            && ur.Rol.InstitucionId == inst && ur.Rol.Activo
            && ur.Rol.Permisos.Any(p => p.Permiso.Recurso == recurso && p.Permiso.Accion == accion), ct);

    public async Task SuspenderAsync(long inst, long usuarioId, string motivo, CancellationToken ct)
    {
        await SuspenderInternoAsync(inst, usuarioId, null, null, motivo, ct);

        var ahora = DateTimeOffset.UtcNow;
        var custodias = await db.CustodiosAcceso
            .Where(c => c.InstitucionId == inst && c.UsuarioId == usuarioId && c.RetiradoEn == null)
            .Select(c => c.Recurso).ToListAsync(ct);
        if (custodias.Count == 0) return;
        await db.CustodiosAcceso
            .Where(c => c.InstitucionId == inst && c.UsuarioId == usuarioId && c.RetiradoEn == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RetiradoEn, ahora), ct);
        foreach (var recurso in custodias)
            await bitacora.Registrar("acceso_reservado_custodia_retirada", "usuario", usuarioId.ToString(),
                JsonSerializer.Serialize(new { recurso, motivo }), ct);
    }

    public Task<int> SuspenderAccesoAsync(long inst, long usuarioId, string recurso, string? accion, string motivo, CancellationToken ct) =>
        SuspenderInternoAsync(inst, usuarioId, recurso, accion, motivo, ct);

    private async Task<int> SuspenderInternoAsync(long inst, long usuarioId, string? recurso, string? accion, string motivo, CancellationToken ct)
    {
        // Sin transaccion abierta (este servicio no las abre): la bitacora va justo despues del SaveChanges del helper.
        var filas = await SuspensionAccesosReservados.SuspenderConfirmadosAsync(db, inst, [usuarioId], recurso, accion, motivo, ct);
        foreach (var f in filas)
            await bitacora.Registrar("acceso_reservado_suspendido", "usuario", usuarioId.ToString(),
                JsonSerializer.Serialize(new { recurso = f.Recurso, accion = f.Accion, motivo = f.MotivoSuspension }), ct);
        return filas.Count;
    }

    public async Task RevocarSinRespaldoAsync(long inst, CancellationToken ct)
    {
        var sinRespaldo = await db.AccesosReservados.AsNoTracking()
            .Where(a => a.InstitucionId == inst && !db.UsuarioRoles.Any(ur => ur.UsuarioId == a.UsuarioId && ur.InstitucionId == inst
                && ur.Rol.InstitucionId == inst && ur.Rol.Activo
                && ur.Rol.Permisos.Any(p => p.Permiso.Recurso == a.Recurso && p.Permiso.Accion == a.Accion)))
            .Select(a => new { a.Id, a.UsuarioId, a.Recurso, a.Accion, a.Estado })
            .ToListAsync(ct);
        if (sinRespaldo.Count == 0) return;

        var ids = sinRespaldo.Select(a => a.Id).ToArray();
        await db.AccesosReservados.Where(a => a.InstitucionId == inst && ids.Contains(a.Id)).ExecuteDeleteAsync(ct);
        foreach (var a in sinRespaldo)
            await bitacora.Registrar("acceso_reservado_revocado", "usuario", a.UsuarioId.ToString(),
                JsonSerializer.Serialize(new { recurso = a.Recurso, accion = a.Accion, estadoAnterior = a.Estado.ToString() }), ct);
    }
}
