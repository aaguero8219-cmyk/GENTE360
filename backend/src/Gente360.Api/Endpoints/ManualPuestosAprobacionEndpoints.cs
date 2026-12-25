using Gente360.Api.Seguridad;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Aprobacion del Manual de Puestos (RQ 08-09) con consolidacion del historial inmutable (RQ 08-08).
/// Requiere manual-puestos.aprobar y ademas ser el aprobador EFECTIVO (el configurado o, si esta inactivo / es el redactor, su
/// jefatura directa) o admin de la institucion. El redactor nunca aprueba su propia version salvo admin (separacion de deberes).
/// Rama step-up (usuario + clave / TOTP). La rama de firma digital (RUBRICA, estado EnFirma) la agrega otra tarea.
/// </summary>
public static class ManualPuestosAprobacionEndpoints
{
    public sealed record Motivo(string? Justificacion);

    public sealed record ItemBandeja(long Id, long ClasePuestoId, string CodigoClase, string NombreCargo, int Version, string Consecutivo,
        string Estado, DateTimeOffset FechaCreacion);

    public const string EntidadStepUp = "manual_puesto";
    private const int MaxJustificacion = 1000;

    public static void MapManualPuestosAprobacion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/manual-puestos/aprobacion").RequireAuthorization().RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "aprobar");

        g.MapGet("/", async (HttpContext http, Gente360DbContext db, ContextoInstitucionPeticion ctx, IResolutorAprobadorManual resolutor, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var admin = ActorHelper.EsAdminInstitucion(actor);
            var filas = await (from d in db.DescripcionesPuesto.AsNoTracking()
                               join c in db.ClasesPuesto.AsNoTracking() on d.ClasePuestoId equals c.Id
                               where d.Estado == EstadoDescripcionPuesto.Pendiente || d.Estado == EstadoDescripcionPuesto.EnFirma
                               orderby d.FechaCreacion
                               select new { d.Id, d.ClasePuestoId, c.Codigo, c.Nombre, d.Version, d.Estado, d.FechaCreacion, d.CreadoPor }).ToListAsync(ct);
            var items = new List<ItemBandeja>();
            foreach (var f in filas)
            {
                if (!admin && !await EsAprobadorEfectivo(db, resolutor, inst, actor, f.CreadoPor, ct)) continue;
                items.Add(new ItemBandeja(f.Id, f.ClasePuestoId, f.Codigo, f.Nombre, f.Version, $"{f.Codigo}-v{f.Version}", f.Estado.ToString(), f.FechaCreacion));
            }
            return Results.Ok(new { items, total = items.Count });
        });

        g.MapPost("/{id:long}/aprobar", async (long id, HttpContext http, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IResolutorAprobadorManual resolutor, IVerificadorStepUp stepUp, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var d = await db.DescripcionesPuesto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return Results.NotFound();
            if (await Autorizar(db, resolutor, inst, actor, d, ct) is { } err) return err;
            // EnFirma: el enganche de la rama RUBRICA; por ahora esta rama solo resuelve desde Pendiente.
            if (d.Estado != EstadoDescripcionPuesto.Pendiente) return NoPendiente(d.Estado);
            if (await stepUp.VerificarAsync(http, actor, inst, EntidadStepUp, id, ct) is { } errStepUp) return errStepUp;

            var ahora = DateTimeOffset.UtcNow;
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                // Reclamo atomico: solo una peticion concurrente pasa de Pendiente a Aprobado.
                var reclamada = await db.DescripcionesPuesto.Where(x => x.Id == id && x.Estado == EstadoDescripcionPuesto.Pendiente)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.Aprobado), ct);
                if (reclamada != 1) return NoPendiente(await db.DescripcionesPuesto.Where(x => x.Id == id).Select(x => x.Estado).FirstAsync(ct));

                var anterior = await db.DescripcionesPuesto.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.ClasePuestoId == d.ClasePuestoId && x.Estado == EstadoDescripcionPuesto.Vigente, ct);
                var itemsAnt = anterior is null ? [] : await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == anterior.Id).ToListAsync(ct);
                var itemsNue = await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == id).ToListAsync(ct);
                var cambios = CalculadorDiffManual.Calcular(anterior, itemsAnt, d, itemsNue);

                if (anterior is not null)
                    await db.DescripcionesPuesto.Where(x => x.Id == anterior.Id)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.Inhabilitada), ct);
                await db.DescripcionesPuesto.Where(x => x.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.Vigente)
                        .SetProperty(x => x.AprobadoPor, actor.Id).SetProperty(x => x.FechaAprobacion, ahora), ct);

                db.HistorialesManualPuesto.Add(new HistorialManualPuesto
                {
                    InstitucionId = inst, ClasePuestoId = d.ClasePuestoId, Numero = d.Version, DescripcionPuestoId = id, Fecha = ahora,
                    UsuarioId = actor.Id, Accion = "Aprobada",
                    Cambios = cambios.Select(c => new CambioHistorialManualPuesto
                        { InstitucionId = inst, Campo = c.Campo, ValorAnterior = c.ValorAnterior, ValorNuevo = c.ValorNuevo }).ToList(),
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = "La versi\u00f3n ya fue resuelta por otra petici\u00f3n; reintente." });
            }
            await bitacora.Registrar("manual_puesto_aprobado", "descripcion_puesto", id.ToString(), $"clase={d.CodigoClase}|v{d.Version}|Vigente", ct);
            return Results.Ok(new { id, estado = EstadoDescripcionPuesto.Vigente.ToString() });
        });

        g.MapPost("/{id:long}/rechazar", (long id, Motivo? cuerpo, HttpContext http, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IResolutorAprobadorManual resolutor, IBitacoraServicio bitacora, CancellationToken ct) =>
            Resolver(id, cuerpo, http, db, ctx, resolutor, bitacora, EstadoDescripcionPuesto.Rechazado, "manual_puesto_rechazado", ct));

        g.MapPost("/{id:long}/devolver", (long id, Motivo? cuerpo, HttpContext http, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IResolutorAprobadorManual resolutor, IBitacoraServicio bitacora, CancellationToken ct) =>
            Resolver(id, cuerpo, http, db, ctx, resolutor, bitacora, EstadoDescripcionPuesto.Devuelto, "manual_puesto_devuelto", ct));
    }

    /// <summary>Rechazo (terminal) o devolucion (editable de nuevo): justificacion obligatoria, la Vigente no se toca.</summary>
    private static async Task<IResult> Resolver(long id, Motivo? cuerpo, HttpContext http, Gente360DbContext db, ContextoInstitucionPeticion ctx,
        IResolutorAprobadorManual resolutor, IBitacoraServicio bitacora, EstadoDescripcionPuesto destino, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var d = await db.DescripcionesPuesto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return Results.NotFound();
        if (await Autorizar(db, resolutor, inst, actor, d, ct) is { } err) return err;
        if (d.Estado != EstadoDescripcionPuesto.Pendiente) return NoPendiente(d.Estado);
        var texto = cuerpo?.Justificacion?.Trim();
        if (string.IsNullOrEmpty(texto) || texto.Length > MaxJustificacion)
            return CatalogosEndpoints.Invalido("justificacion", $"La justificaci\u00f3n es obligatoria (m\u00e1ximo {MaxJustificacion} caracteres).");
        var filas = await db.DescripcionesPuesto.Where(x => x.Id == id && x.Estado == EstadoDescripcionPuesto.Pendiente)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, destino), ct);
        if (filas != 1) return Results.Conflict(new { error = "La versi\u00f3n ya fue resuelta por otra petici\u00f3n; reintente." });
        await bitacora.Registrar(accion, "descripcion_puesto", id.ToString(), $"clase={d.CodigoClase}|v{d.Version}|{destino}|{texto}", ct);
        return Results.Ok(new { id, estado = destino.ToString() });
    }

    private static IResult NoPendiente(EstadoDescripcionPuesto e) =>
        Results.Conflict(new { error = $"La versi\u00f3n est\u00e1 en estado {e}; solo se resuelve una versi\u00f3n Pendiente." });

    /// <summary>403 si el actor no puede resolver esta version: admin siempre; el resto solo si es el aprobador efectivo y no el redactor.</summary>
    private static async Task<IResult?> Autorizar(Gente360DbContext db, IResolutorAprobadorManual resolutor, long inst, Usuario actor, DescripcionPuesto d, CancellationToken ct)
    {
        if (ActorHelper.EsAdminInstitucion(actor)) return null;
        if (actor.Id == d.CreadoPor)
            return Results.Json(new { error = "Separaci\u00f3n de deberes: el redactor no resuelve su propia versi\u00f3n." }, statusCode: StatusCodes.Status403Forbidden);
        return await EsAprobadorEfectivo(db, resolutor, inst, actor, d.CreadoPor, ct)
            ? null
            : Results.Json(new { error = "No es el aprobador asignado a esta versi\u00f3n." }, statusCode: StatusCodes.Status403Forbidden);
    }

    private static async Task<bool> EsAprobadorEfectivo(Gente360DbContext db, IResolutorAprobadorManual resolutor, long inst, Usuario actor, long redactorUsuarioId, CancellationToken ct)
    {
        if (actor.PersonaId is not { } personaActor || actor.Id == redactorUsuarioId) return false;
        var personaRedactor = await db.Usuarios.AsNoTracking().Where(u => u.Id == redactorUsuarioId).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
        var efectivo = await resolutor.ResolverAsync(inst, personaRedactor, DateOnly.FromDateTime(DateTime.UtcNow), ct);
        return efectivo == personaActor;
    }
}
