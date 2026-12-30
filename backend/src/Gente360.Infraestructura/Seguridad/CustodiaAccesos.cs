using System.Linq.Expressions;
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

    // ---- Aptitud de custodia: UNICA definicion de "que hace inapta a quien tiene un rol". La usan ValidarCandidatoAsync
    // (designar/confirmar) y los bloqueos de asignacion/edicion de roles, para que no puedan divergir. ----

    private enum Inaptitud { Administracion, EditaAccesos, Reservado }

    /// <summary>Permisos que asignan accesos (roles.editar, usuarios.editar): quien asigna no puede confirmar.</summary>
    private static readonly Expression<Func<Permiso, bool>> EditaAccesos = p =>
        (p.Recurso == "roles" && p.Accion == "editar") || (p.Recurso == "usuarios" && p.Accion == "editar");

    /// <summary>
    /// Primera causa de inaptitud (en orden: administracion, edicion de accesos, recurso reservado) para un conjunto de
    /// roles descrito por "tiene algun rol EsAdmin" y sus permisos. null = no inhabilita.
    /// </summary>
    private static async Task<(Inaptitud Tipo, string? Recurso)?> InaptitudAsync(bool esAdmin, IQueryable<Permiso> permisos,
        CancellationToken ct)
    {
        if (esAdmin) return (Inaptitud.Administracion, null);
        if (await permisos.AnyAsync(EditaAccesos, ct)) return (Inaptitud.EditaAccesos, null);
        var reservados = RecursosReservados.Todos();
        var recurso = await permisos.Where(p => reservados.Contains(p.Recurso))
            .Select(p => p.Recurso).OrderBy(r => r).FirstOrDefaultAsync(ct);
        return recurso is null ? null : (Inaptitud.Reservado, recurso);
    }

    /// <summary>Recurso reservado (orden estable) del que el usuario es custodia vigente en la institucion; null = no custodia.</summary>
    private Task<string?> CustodiaVigenteAsync(long inst, long usuarioId, CancellationToken ct) =>
        db.CustodiosAcceso.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.UsuarioId == usuarioId && c.RetiradoEn == null)
            .Select(c => c.Recurso).OrderBy(r => r).FirstOrDefaultAsync(ct);

    public async Task<string?> ValidarCandidatoAsync(long inst, long usuarioId, CancellationToken ct)
    {
        if (!await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo, ct))
            return "El usuario no existe o no est\u00e1 activo en la instituci\u00f3n.";

        // Estricto: cuenta cualquier rol asignado, activo o no (un rol inactivo se puede reactivar sin pasar por aqui).
        var roles = db.UsuarioRoles.AsNoTracking().Where(ur => ur.UsuarioId == usuarioId);
        var causa = await InaptitudAsync(await roles.AnyAsync(ur => ur.Rol.EsAdmin, ct),
            roles.SelectMany(ur => ur.Rol.Permisos).Select(p => p.Permiso), ct);
        return causa switch
        {
            null => null,
            { Tipo: Inaptitud.Administracion } => "Tiene un rol de administraci\u00f3n.",
            { Tipo: Inaptitud.EditaAccesos } => "Puede editar roles o usuarios: quien asigna accesos no puede confirmarlos.",
            // Quien custodia un recurso reservado nunca lo recibe: ni ella misma ni la otra custodia podrian confirmarlo.
            { Recurso: var r } => $"Tiene un rol con acceso a {r}: quien custodia no puede recibir ese acceso.",
        };
    }

    public async Task<string?> ConflictoRolesDeCustodiaAsync(long inst, long usuarioId, IReadOnlyCollection<long> rolIds,
        CancellationToken ct)
    {
        if (rolIds.Count == 0 || await CustodiaVigenteAsync(inst, usuarioId, ct) is not { } custodiado) return null;
        var ids = rolIds.ToArray();
        // Roles de la institucion, activos o no (mismo criterio estricto que ValidarCandidatoAsync).
        var causa = await InaptitudAsync(
            await db.Roles.AsNoTracking().AnyAsync(r => ids.Contains(r.Id) && r.InstitucionId == inst && r.EsAdmin, ct),
            db.RolPermisos.AsNoTracking().Where(rp => ids.Contains(rp.RolId) && rp.Rol!.InstitucionId == inst).Select(rp => rp.Permiso),
            ct);
        if (causa is null) return null;
        var quien = $"La persona es custodia de {custodiado}";
        return causa.Value switch
        {
            { Tipo: Inaptitud.Administracion } =>
                $"{quien}: un rol de administraci\u00f3n le har\u00eda perder la aptitud de custodia.",
            { Tipo: Inaptitud.EditaAccesos } =>
                $"{quien}: un rol que edita roles o usuarios le har\u00eda perder la aptitud de custodia (quien asigna accesos no puede confirmarlos).",
            { Recurso: var r } => $"{quien}: no puede recibir un rol con acceso a {r}.",
        } + " Retire primero su designaci\u00f3n como custodia.";
    }

    public async Task<string?> ConflictoEdicionRolAsync(long inst, long rolId, bool pasaAAdministracion,
        IReadOnlyCollection<long> permisosAgregados, CancellationToken ct)
    {
        var ids = permisosAgregados.ToArray();
        var causa = await InaptitudAsync(pasaAAdministracion, db.Permisos.AsNoTracking().Where(p => ids.Contains(p.Id)), ct);
        if (causa is null) return null;
        // Solo importa si alguna custodia vigente de la institucion tiene el rol.
        var custodiado = await db.CustodiosAcceso.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.RetiradoEn == null
                && db.UsuarioRoles.Any(ur => ur.UsuarioId == c.UsuarioId && ur.RolId == rolId && ur.InstitucionId == inst))
            .Select(c => c.Recurso).OrderBy(r => r).FirstOrDefaultAsync(ct);
        if (custodiado is null) return null;
        var quien = $"Una persona custodia de {custodiado} tiene este rol";
        return causa.Value switch
        {
            { Tipo: Inaptitud.Administracion } =>
                $"{quien}: hacerlo de administraci\u00f3n le har\u00eda perder la aptitud de custodia.",
            { Tipo: Inaptitud.EditaAccesos } =>
                $"{quien}: agregarle la edici\u00f3n de roles o usuarios le har\u00eda perder la aptitud de custodia.",
            { Recurso: var r } => $"{quien}: no se le puede agregar acceso a {r}.",
        } + " Retire primero el rol a la persona custodia o su designaci\u00f3n.";
    }

    public async Task<IReadOnlyList<AccesoPorConfirmar>> PendientesAsync(long inst, string recurso, CancellationToken ct)
    {
        var otorgados = await (
            from ur in db.UsuarioRoles.AsNoTracking()
            where ur.InstitucionId == inst && ur.Rol.InstitucionId == inst && ur.Rol.Activo
                && ur.Usuario!.InstitucionId == inst && ur.Usuario.Activo
            from rp in ur.Rol.Permisos
            where rp.Permiso.Recurso == recurso
            select new { ur.UsuarioId, ur.Usuario!.Nombre, ur.Usuario.Correo, ur.Usuario.DebeCambiarClave, rp.Permiso.Accion, Rol = ur.Rol.Nombre })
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
                string.Join(", ", g.Select(x => x.Rol).Distinct().Order(StringComparer.Ordinal)), g.First().DebeCambiarClave))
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
        bool verificado, CancellationToken ct)
    {
        if (custodioId == usuarioId) return ResultadoConfirmacion.EsPropio;
        if (!RecursosReservados.Es(recurso)
            || !await EsCustodioAsync(inst, custodioId, recurso, ct)
            || await ValidarCandidatoAsync(inst, custodioId, ct) is not null)
            return ResultadoConfirmacion.NoEsCustodio;

        // Limpia confirmaciones que ningun rol respalda (proceso interrumpido entre guardar roles y limpiar).
        await RevocarSinRespaldoAsync(inst, ct);

        // Usuario de OTRA institucion: mismo resultado que inexistente (no revela su existencia).
        var claveTemporal = await db.Usuarios.AsNoTracking()
            .Where(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo)
            .Select(u => (bool?)u.DebeCambiarClave).FirstOrDefaultAsync(ct);
        if (claveTemporal is null) return ResultadoConfirmacion.UsuarioInactivo;
        // La persona destino custodia este mismo recurso: nunca lo recibe (no se crea ni se reactiva la fila).
        if (await db.CustodiosAcceso.AsNoTracking().AnyAsync(c => c.InstitucionId == inst && c.UsuarioId == usuarioId
                && c.Recurso == recurso && c.RetiradoEn == null, ct))
            return ResultadoConfirmacion.DestinoEsCustodio;
        if (!await OtorgadoPorRolAsync(inst, usuarioId, recurso, accion, ct))
            return ResultadoConfirmacion.SinPermisoEnRol;
        // Quien administra conoce la clave temporal: si se confirmara ahora, podria cambiarla y quedarse con el acceso.
        if (claveTemporal.Value) return ResultadoConfirmacion.ClaveTemporal;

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
            JsonSerializer.Serialize(new { recurso, accion, estadoAnterior = anterior?.ToString(), verificadoConLaPersona = verificado }), ct);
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

    public async Task<IReadOnlyList<VinculoPorConfirmar>> VinculosPorConfirmarAsync(long inst, CancellationToken ct) =>
        await (
            from u in db.Usuarios.AsNoTracking()
            join p in db.Personas.AsNoTracking() on u.PersonaId equals p.Id
            where u.InstitucionId == inst && u.Activo && p.InstitucionId == inst
                && (u.PersonaConfirmadaId == null || u.PersonaConfirmadaId != u.PersonaId)
            orderby u.Nombre, u.Id
            select new VinculoPorConfirmar(u.Id, u.Nombre, u.Correo, p.Id,
                (p.Nombre + " " + p.PrimerApellido + " " + (p.SegundoApellido ?? "")).Trim(), u.DebeCambiarClave))
            .ToListAsync(ct);

    public async Task<ResultadoConfirmacion> ConfirmarVinculoAsync(long inst, long custodioId, long usuarioId, bool verificado,
        CancellationToken ct)
    {
        if (custodioId == usuarioId) return ResultadoConfirmacion.EsPropio;
        if (!await EsCustodioAsync(inst, custodioId, RecursosReservados.Planilla, ct)
            || await ValidarCandidatoAsync(inst, custodioId, ct) is not null)
            return ResultadoConfirmacion.NoEsCustodio;

        // Usuario de OTRA institucion, inactivo o sin persona: mismo resultado que inexistente.
        var destino = await db.Usuarios.AsNoTracking()
            .Where(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo && u.PersonaId != null)
            .Select(u => new { PersonaId = u.PersonaId!.Value, u.DebeCambiarClave })
            .FirstOrDefaultAsync(ct);
        if (destino is null) return ResultadoConfirmacion.UsuarioInactivo;
        // Quien administra conoce la clave temporal: podria entrar como esa persona y ver su planilla.
        if (destino.DebeCambiarClave) return ResultadoConfirmacion.ClaveTemporal;

        // Condicionado a la persona leida: si otro proceso la cambio entretanto, no se confirma una persona no revisada.
        var filas = await db.Usuarios
            .Where(u => u.Id == usuarioId && u.InstitucionId == inst && u.Activo && u.PersonaId == destino.PersonaId
                && !u.DebeCambiarClave)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.PersonaConfirmadaId, destino.PersonaId), ct);
        if (filas == 0) return ResultadoConfirmacion.UsuarioInactivo;

        await bitacora.Registrar("usuario_persona_vinculo_confirmado", "usuario", usuarioId.ToString(),
            JsonSerializer.Serialize(new { personaId = destino.PersonaId, verificadoConLaPersona = verificado }), ct);
        return ResultadoConfirmacion.Confirmado;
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
