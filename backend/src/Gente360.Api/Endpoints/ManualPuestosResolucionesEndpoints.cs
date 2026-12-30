using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Resolución legal del Manual de Puestos (Inc 30 §6.5, §6.9): pluses salariales asignados a un puesto, con observación
/// obligatoria en cada alta y baja y el historial derivado de las mismas filas. Lectura = manual-puestos.ver; cambios =
/// manual-puestos.gestionar (no pasan por el módulo ni por los permisos reservados de /planillas). Solo se expone la
/// identificación del plus (id, código, nombre): nunca montos ni la estructura de columnas. El guardado va en UNA
/// transacción sobre un solo contexto, con la fila de la plaza bloqueada; el índice único parcial es la última guarda.
/// La bitácora se escribe después del commit y lleva solo ids. Al quitar un plus se cierran, en la misma transacción, sus valores
/// abiertos del Inc 34 (sin bitácora propia).
/// </summary>
public static class ManualPuestosResolucionesEndpoints
{
    private const int ObservacionMax = 1000;

    public sealed record CambioPlus(long? PlusId, string? Observacion);
    public sealed record ResolucionesCambios(IReadOnlyList<CambioPlus>? Asignar, IReadOnlyList<CambioPlus>? Quitar);

    public sealed record PlusVigente(long PlusId, string Codigo, string Nombre, DateTimeOffset AsignadoEn, string Observacion);
    public sealed record PlusEvento(long PlusId, string Codigo, string Nombre, string Accion, DateTimeOffset Fecha, long? UsuarioId, string? Observacion);
    public sealed record PlusDisponible(long PlusId, string Codigo, string Nombre);
    public sealed record Resoluciones(IReadOnlyList<PlusVigente> Vigentes, IReadOnlyList<PlusEvento> Historial, IReadOnlyList<PlusDisponible> Disponibles);

    public static void MapManualPuestosResoluciones(this IEndpointRouteBuilder app)
    {
        const string ruta = "/manual-puestos/puestos/{plazaId:long}/resoluciones";
        app.MapGroup(ruta).RequireAuthorization().RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "ver").MapGet("", LeerAsync);
        app.MapGroup(ruta).RequireAuthorization().RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "gestionar").MapPut("", GuardarAsync);
    }

    private static async Task<IResult> LeerAsync(long plazaId, ContextoInstitucionPeticion ctx, IEstructuraPuestos estructura,
        PlanillasDbContext db, IReloj reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (await estructura.PuestoAsync(inst, plazaId, reloj.HoyCR(), ct) is null) return Results.NotFound();

        var filas = await (from pp in db.PlusesPuesto.AsNoTracking()
                           join pl in db.Pluses.AsNoTracking() on new { Id = pp.PlusId, pp.InstitucionId } equals new { pl.Id, pl.InstitucionId }
                           where pp.InstitucionId == inst && pp.PlazaId == plazaId
                           select new { pp, pl.Codigo, Nombre = pl.Descripcion })
            .ToListAsync(ct);

        var vigentes = filas.Where(f => f.pp.RetiradoEn is null).OrderBy(f => f.Codigo, StringComparer.Ordinal)
            .Select(f => new PlusVigente(f.pp.PlusId, f.Codigo, f.Nombre, f.pp.AsignadoEn, f.pp.ObservacionAsignacion)).ToList();

        // Historial derivado: cada fila aporta un evento "asignado" y, si fue retirada, uno "retirado". Mas reciente primero.
        var eventos = new List<PlusEvento>();
        foreach (var f in filas)
        {
            eventos.Add(new PlusEvento(f.pp.PlusId, f.Codigo, f.Nombre, "asignado", f.pp.AsignadoEn, f.pp.AsignadoPor, f.pp.ObservacionAsignacion));
            if (f.pp.RetiradoEn is { } retirado)
                eventos.Add(new PlusEvento(f.pp.PlusId, f.Codigo, f.Nombre, "retirado", retirado, f.pp.RetiradoPor, f.pp.ObservacionRetiro));
        }
        var historial = eventos.OrderByDescending(e => e.Fecha).ThenByDescending(e => e.Accion == "retirado").ThenBy(e => e.PlusId).ToList();

        var idsVigentes = vigentes.Select(v => v.PlusId).ToList();
        var disponibles = await db.Pluses.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Activo && !idsVigentes.Contains(p.Id))
            .OrderBy(p => p.Codigo)
            .Select(p => new PlusDisponible(p.Id, p.Codigo, p.Descripcion))
            .ToListAsync(ct);

        return Results.Ok(new Resoluciones(vigentes, historial, disponibles));
    }

    private static async Task<IResult> GuardarAsync(long plazaId, ResolucionesCambios? cuerpo, ContextoInstitucionPeticion ctx,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, IReloj dia, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var asignar = cuerpo?.Asignar ?? [];
        var quitar = cuerpo?.Quitar ?? [];
        if (Validar(asignar, quitar) is { } error) return error;

        var asignados = new List<long>();
        var retirados = new List<long>();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Bloqueo de la plaza (misma conexion y transaccion): serializa los guardados del puesto. Solo plazas con clase y
            // no eliminadas son un puesto (§6.9); lo demas es 404.
            var bloqueada = await db.Database
                .SqlQuery<long>($"SELECT id AS \"Value\" FROM public.plaza WHERE id = {plazaId} AND institucion_id = {inst} AND clase_de_puesto_id IS NOT NULL AND estado <> 'Eliminada' FOR UPDATE")
                .ToListAsync(ct);
            if (bloqueada.Count == 0) return Results.NotFound();

            var ahora = reloj.GetUtcNow();
            var idsAsignar = asignar.Select(a => a.PlusId!.Value).ToList();
            var activos = await db.Pluses.AsNoTracking()
                .Where(p => p.InstitucionId == inst && p.Activo && idsAsignar.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct);
            var idsQuitar = quitar.Select(q => q.PlusId!.Value).ToList();
            var vigentes = await db.PlusesPuesto
                .Where(x => x.InstitucionId == inst && x.PlazaId == plazaId && x.RetiradoEn == null
                    && (idsAsignar.Contains(x.PlusId) || idsQuitar.Contains(x.PlusId)))
                .ToDictionaryAsync(x => x.PlusId, ct);

            foreach (var a in asignar)
            {
                var plusId = a.PlusId!.Value;
                if (!activos.Contains(plusId)) return Conflicto("El plus no existe o est\u00e1 inactivo y no se puede asignar.");
                if (vigentes.ContainsKey(plusId)) return Conflicto("El plus ya est\u00e1 vigente en el puesto.");
                db.PlusesPuesto.Add(new PlusPuesto
                {
                    InstitucionId = inst, PlazaId = plazaId, PlusId = plusId, AsignadoEn = ahora, AsignadoPor = actor,
                    ObservacionAsignacion = a.Observacion!.Trim(),
                });
                asignados.Add(plusId);
            }
            foreach (var q in quitar)
            {
                var plusId = q.PlusId!.Value;
                if (!vigentes.TryGetValue(plusId, out var fila)) return Conflicto("El plus no est\u00e1 vigente en el puesto.");
                fila.RetiradoEn = ahora;
                fila.RetiradoPor = actor;
                fila.ObservacionRetiro = q.Observacion!.Trim();
                retirados.Add(plusId);
            }
            // Inc 34: los valores abiertos de las asignaciones que se quitan se cierran con ellas (bloqueo por id despues del de la
            // plaza); quien retira es quien los cierra. Reasignar crea otra fila de plus_puesto, que no hereda valores.
            var quitadas = retirados.Select(p => vigentes[p].Id).ToArray();
            await PlanillasValoresPuestoEndpoints.CerrarAbiertosAsync(db, inst, quitadas, null, actor, ahora, dia.HoyCR(), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation })
        {
            return Conflicto("El plus ya est\u00e1 vigente en el puesto o no existe.");
        }

        var id = plazaId.ToString(CultureInfo.InvariantCulture);
        foreach (var plusId in retirados)
            await bitacora.Registrar("puesto_plus_retirado", "plaza", id, JsonSerializer.Serialize(new { plazaId, plusId }), ct);
        foreach (var plusId in asignados)
            await bitacora.Registrar("puesto_plus_asignado", "plaza", id, JsonSerializer.Serialize(new { plazaId, plusId }), ct);
        return Results.NoContent();
    }

    /// <summary>Acumula todos los problemas del cuerpo en un solo 400 (nada se escribe si hay alguno).</summary>
    private static IResult? Validar(IReadOnlyList<CambioPlus> asignar, IReadOnlyList<CambioPlus> quitar)
    {
        var errores = new Dictionary<string, string[]>();
        if (asignar.Count == 0 && quitar.Count == 0)
            errores["cambios"] = ["Indique al menos un plus por asignar o por quitar."];
        Revisar("asignar", asignar, errores);
        Revisar("quitar", quitar, errores);
        var repetidoEntreListas = asignar.Where(a => a?.PlusId is not null).Select(a => a.PlusId)
            .Intersect(quitar.Where(q => q?.PlusId is not null).Select(q => q.PlusId)).Any();
        if (repetidoEntreListas) errores["cambios"] = ["Un plus no puede estar a la vez en asignar y en quitar."];
        return errores.Count > 0 ? Results.ValidationProblem(errores) : null;
    }

    private static void Revisar(string lista, IReadOnlyList<CambioPlus> cambios, Dictionary<string, string[]> errores)
    {
        var vistos = new HashSet<long>();
        for (var i = 0; i < cambios.Count; i++)
        {
            var c = cambios[i];
            if (c?.PlusId is not { } plusId) { errores[$"{lista}[{i}].plusId"] = ["El plus es obligatorio."]; continue; }
            if (!vistos.Add(plusId)) errores[$"{lista}[{i}].plusId"] = ["El plus est\u00e1 repetido en la lista."];
            var obs = c.Observacion?.Trim() ?? "";
            if (obs.Length == 0 || obs.Length > ObservacionMax)
                errores[$"{lista}[{i}].observacion"] = [$"La observaci\u00f3n es obligatoria (1 a {ObservacionMax} caracteres)."];
        }
    }

    private static IResult Conflicto(string mensaje) => Results.Conflict(new { mensaje });
}
