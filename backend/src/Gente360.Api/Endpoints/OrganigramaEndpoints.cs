using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text.Json;

namespace Gente360.Api.Endpoints;

public static class OrganigramaEndpoints
{
    public const string Recurso = "organigrama";
    public const string AccionGestionar = "gestionar";

    public sealed record TipoUnidadAlta(string? Codigo, string? Nombre, int? NivelDefault, int? Orden, bool? Activo);
    public sealed record TipoUnidadDto(long Id, string Codigo, string Nombre, int NivelDefault, int Orden, bool Activo);

    public static void MapOrganigrama(this IEndpointRouteBuilder app)
    {
        // Lectura: cualquier usuario autenticado. Escritura: organigrama.gestionar dentro de una institucion.
        var g = app.MapGroup("/organigrama").RequireAuthorization().RequierePermisoEscritura(Recurso, AccionGestionar);
        MapTiposUnidad(g.MapGroup("/tipos-unidad"));
        MapJefaturas(g);
        MapDelegaciones(g.MapGroup("/delegaciones"));
        MapArbol(g);
        MapAprobadores(app);
        MapSnapshots(app);
        MapHuecos(app);
    }


    public sealed record TipoUnidadResumen(string Codigo, string Nombre);
    public sealed record JefaturaResumen(long PersonaId, string Nombre);
    public sealed record NodoUnidad(long Id, string Codigo, string Nombre, long? PadreId, TipoUnidadResumen? Tipo, int NivelJerarquico,
        JefaturaResumen? Jefatura, List<NodoUnidad> Hijos);


    // Arbol de unidades con tipo, nivel y la jefatura vigente a hoy. Lectura libre autenticada (dentro de una institucion).
    private static void MapArbol(RouteGroupBuilder g) =>
        g.MapGet("/arbol", async (Gente360DbContext db, IReloj reloj, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.Ok(Array.Empty<NodoUnidad>());
            var hoy = reloj.HoyCR();
            var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst && u.Activo).OrderBy(u => u.Codigo).ToListAsync(ct);
            var tipos = await db.TiposUnidad.AsNoTracking().Where(t => t.InstitucionId == inst).ToDictionaryAsync(t => t.Id, ct);
            var jefes = await db.JefaturasUnidad.AsNoTracking()
                .Where(j => j.InstitucionId == inst && j.VigenciaDesde <= hoy && (j.VigenciaHasta == null || j.VigenciaHasta > hoy))
                .ToListAsync(ct);
            var ids = jefes.Select(j => j.PersonaId).Distinct().ToList();
            var nombres = await db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
                .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido }).ToDictionaryAsync(p => p.Id, ct);
            var jefePorUnidad = jefes.GroupBy(j => j.UnidadId).ToDictionary(x => x.Key, x => x.First());

            var nodos = unidades.ToDictionary(u => u.Id, u =>
            {
                var tipo = u.TipoUnidadId is { } t && tipos.TryGetValue(t, out var tu) ? new TipoUnidadResumen(tu.Codigo, tu.Nombre) : null;
                JefaturaResumen? jef = null;
                if (jefePorUnidad.TryGetValue(u.Id, out var j) && nombres.TryGetValue(j.PersonaId, out var n))
                    jef = new JefaturaResumen(j.PersonaId, string.Join(' ', new[] { n.Nombre, n.PrimerApellido, n.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))));
                return new NodoUnidad(u.Id, u.Codigo, u.Nombre, u.PadreId, tipo, u.NivelJerarquico, jef, []);
            });
            var raices = new List<NodoUnidad>();
            foreach (var u in unidades)
            {
                if (u.PadreId is { } p && nodos.TryGetValue(p, out var padre)) padre.Hijos.Add(nodos[u.Id]);
                else raices.Add(nodos[u.Id]);
            }
            return Results.Ok(raices);
        });

    // Cadena de aprobadores resuelta. Gate: permiso organigrama.ver, admin de institucion, o alcance sobre la persona.
    // Sin acceso (o persona inexistente / de otra institucion) responde 404, sin revelar existencia.
    private static void MapAprobadores(IEndpointRouteBuilder app) =>
        app.MapGet("/aprobadores", async (string? tramite, long solicitante, DateOnly? fecha, HttpContext http, ContextoInstitucionPeticion ctx,
            IReloj reloj, IPersonaRepositorio personas, IAlcancePoblacion alcance, IAutorizacion autorizacion,
            IResolutorCadenaAprobacion resolutor, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (string.IsNullOrWhiteSpace(tramite) || tramite.Length > 50) return CatalogosEndpoints.Invalido("tramite", "Indique el tr\u00e1mite (por ejemplo vacaciones o permisos).");
            if (await personas.ObtenerAsync(inst, solicitante, ct) is null) return Results.NotFound();
            var permitido = ActorHelper.EsAdminInstitucion(actor) || autorizacion.Puede(actor, Recurso, "ver")
                || await AlcanceHelper.EnAlcanceAsync(actor, inst, solicitante, personas, alcance, ct);
            if (!permitido) return Results.NotFound();
            return Results.Ok(await resolutor.ResolverAsync(inst, tramite, solicitante, fecha ?? reloj.HoyCR(), ct));
        }).RequireAuthorization();

    public sealed record HuecoOrganigrama(long UnidadId, string Codigo, string Nombre, string Tipo);

    // Huecos: unidades activas sin jefatura vigente a hoy ("SinJefatura") o sin tipo ("SinTipo"); una fila por condicion.
    // Gate: organigrama.ver o admin de institucion.
    private static void MapHuecos(IEndpointRouteBuilder app) =>
        app.MapGet("/organigrama/huecos", async (HttpContext http, ContextoInstitucionPeticion ctx, IAutorizacion autorizacion,
            Gente360DbContext db, IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!ActorHelper.EsAdminInstitucion(actor) && !autorizacion.Puede(actor, Recurso, "ver")) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var hoy = reloj.HoyCR();
            var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst && u.Activo).OrderBy(u => u.Codigo).ToListAsync(ct);
            var conJefe = (await db.JefaturasUnidad.AsNoTracking()
                .Where(j => j.InstitucionId == inst && j.VigenciaDesde <= hoy && (j.VigenciaHasta == null || j.VigenciaHasta > hoy))
                .Select(j => j.UnidadId).Distinct().ToListAsync(ct)).ToHashSet();
            var huecos = new List<HuecoOrganigrama>();
            foreach (var u in unidades)
            {
                if (!conJefe.Contains(u.Id)) huecos.Add(new HuecoOrganigrama(u.Id, u.Codigo, u.Nombre, "SinJefatura"));
                if (u.TipoUnidadId is null) huecos.Add(new HuecoOrganigrama(u.Id, u.Codigo, u.Nombre, "SinTipo"));
            }
            return Results.Ok(huecos);
        }).RequireAuthorization();

    public sealed record SnapshotDto(long Id, string EntidadTipo, long EntidadId, DateOnly FechaResolucion, JsonElement Cadena, long? RegistradoPor, DateTimeOffset FechaCreacion);

    // Snapshots de la cadena resuelta al aprobar (append-only). Lectura: organigrama.ver o admin de institucion.
    private static void MapSnapshots(IEndpointRouteBuilder app) =>
        app.MapGet("/organigrama/snapshots", async (string? entidadTipo, long? entidadId, HttpContext http, ContextoInstitucionPeticion ctx,
            ISnapshotCadenaRepositorio repo, IAutorizacion autorizacion, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!ActorHelper.EsAdminInstitucion(actor) && !autorizacion.Puede(actor, Recurso, "ver")) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (string.IsNullOrWhiteSpace(entidadTipo) || entidadTipo.Length > 50 || entidadId is null) return CatalogosEndpoints.Invalido("entidadTipo", "Indique entidadTipo y entidadId.");
            var lista = await repo.ListarAsync(inst, entidadTipo.Trim().ToLowerInvariant(), entidadId.Value, ct);
            return Results.Ok(lista.Select(s => new SnapshotDto(s.Id, s.EntidadTipo, s.EntidadId, s.FechaResolucion,
                JsonSerializer.Deserialize<JsonElement>(s.CadenaJson), s.RegistradoPor, s.FechaCreacion)));
        }).RequireAuthorization();

    /// <summary>
    /// Persiste la foto de la cadena resuelta tras una aprobacion. Best-effort: la aprobacion ya esta hecha, asi que un fallo
    /// aqui se registra en bitacora y NUNCA rompe la respuesta.
    /// </summary>
    public static async Task RegistrarSnapshotAsync(HttpContext http, long inst, long usuarioId, string tipo, long entidadId, long personaId, CancellationToken ct)
    {
        try
        {
            var sp = http.RequestServices;
            var hoy = sp.GetRequiredService<IReloj>().HoyCR();
            var cadena = await sp.GetRequiredService<IResolutorCadenaAprobacion>().ResolverAsync(inst, tipo, personaId, hoy, ct);
            await sp.GetRequiredService<ISnapshotCadenaRepositorio>().GuardarAsync(inst, usuarioId, tipo, entidadId, cadena, hoy, ct);
        }
        catch (Exception ex)
        {
            try { await http.RequestServices.GetRequiredService<IBitacoraServicio>().Registrar("snapshot_cadena_fallido", tipo, entidadId.ToString(), ex.Message.Length > 300 ? ex.Message[..300] : ex.Message, CancellationToken.None); }
            catch { /* auditoria best-effort */ }
        }
    }

    public sealed record DelegacionAlta(long Delegante, long Suplente, AlcanceDelegacion Alcance, string? TipoTramite,
        DateOnly Desde, DateOnly? Hasta, MotivoDelegacion Motivo, decimal? LimiteMonto, string? Observacion);
    public sealed record DelegacionDto(long Id, long PersonaDeleganteId, long PersonaSuplenteId, AlcanceDelegacion Alcance, string? TipoTramite,
        DateOnly VigenciaDesde, DateOnly? VigenciaHasta, MotivoDelegacion Motivo, OrigenDelegacion Origen, decimal? LimiteMonto, string? Observacion);

    private static DelegacionDto Dto(DelegacionAprobacion d) => new(d.Id, d.PersonaDeleganteId, d.PersonaSuplenteId, d.Alcance, d.TipoTramite,
        d.VigenciaDesde, d.VigenciaHasta, d.Motivo, d.Origen, d.LimiteMonto, d.Observacion);

    private static void MapDelegaciones(RouteGroupBuilder g)
    {
        g.MapGet("/", async (long? persona, IDelegacionRepositorio repo, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
            ctx.InstitucionId is { } inst
                ? Results.Ok((await repo.ListarAsync(inst, persona, ct)).Select(Dto))
                : Results.Ok(Array.Empty<DelegacionDto>()));

        g.MapPost("/", async (DelegacionAlta a, IDelegacionRepositorio repo, ContextoInstitucionPeticion ctx, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (a.LimiteMonto is < 0) return CatalogosEndpoints.Invalido("limiteMonto", "El l\u00edmite de monto no puede ser negativo.");
            var d = new DelegacionAprobacion
            {
                InstitucionId = ctx.InstitucionId!.Value, PersonaDeleganteId = a.Delegante, PersonaSuplenteId = a.Suplente,
                Alcance = a.Alcance, TipoTramite = a.TipoTramite, VigenciaDesde = a.Desde, VigenciaHasta = a.Hasta,
                Motivo = a.Motivo, LimiteMonto = a.LimiteMonto, Observacion = a.Observacion,
            };
            return await repo.CrearAsync(d, usuario.UsuarioId ?? 0, ct) switch
            {
                ResultadoDelegacion.AutoDelegacion => CatalogosEndpoints.Invalido("suplente", "El suplente no puede ser el mismo delegante."),
                ResultadoDelegacion.RangoInvalido => CatalogosEndpoints.Invalido("hasta", "La fecha final debe ser posterior a la inicial."),
                ResultadoDelegacion.TramiteInvalido => CatalogosEndpoints.Invalido("tipoTramite", "Indique el tipo de tr\u00e1mite de la delegaci\u00f3n."),
                ResultadoDelegacion.DatosInvalidos => CatalogosEndpoints.Invalido("observacion", "La observaci\u00f3n (m\u00e1x. 500) o el tipo de tr\u00e1mite (m\u00e1x. 50) exceden la longitud permitida."),
                ResultadoDelegacion.PersonaInvalida => CatalogosEndpoints.Invalido("delegante", "El delegante o el suplente no existe."),
                ResultadoDelegacion.SolapeTotal => Results.Conflict(new { error = "El delegante ya tiene una delegaci\u00f3n del mismo alcance en ese rango de fechas." }),
                _ => Results.Created($"/organigrama/delegaciones?persona={a.Delegante}", Dto(d)),
            };
        });

        g.MapDelete("/{id:long}", async (long id, IDelegacionRepositorio repo, ContextoInstitucionPeticion ctx, IContextoUsuario usuario, CancellationToken ct) =>
            await repo.EliminarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId ?? 0, id, ct) ? Results.NoContent() : Results.NotFound());
    }

    public sealed record JefaturaAlta(long PersonaId, DateOnly Desde, DateOnly? Hasta, string? Observacion);
    public sealed record JefaturaDto(long Id, long UnidadId, long PersonaId, DateOnly VigenciaDesde, DateOnly? VigenciaHasta, string? Observacion);

    private static JefaturaDto Dto(JefaturaUnidad j) => new(j.Id, j.UnidadId, j.PersonaId, j.VigenciaDesde, j.VigenciaHasta, j.Observacion);

    private static void MapJefaturas(RouteGroupBuilder g)
    {
        g.MapGet("/unidades/{id:long}/jefaturas", async (long id, IJefaturaUnidadRepositorio repo, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
            ctx.InstitucionId is { } inst
                ? Results.Ok((await repo.HistoriaAsync(inst, id, ct)).Select(Dto))
                : Results.Ok(Array.Empty<JefaturaDto>()));

        g.MapPost("/unidades/{id:long}/jefaturas", async (long id, JefaturaAlta a, IJefaturaUnidadRepositorio repo,
            ContextoInstitucionPeticion ctx, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var r = await repo.AsignarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId ?? 0, id, a.PersonaId, a.Desde, a.Hasta, a.Observacion, ct);
            switch (r)
            {
                case ResultadoJefatura.Solapada:
                    return Results.Conflict(new { error = "La unidad ya tiene una jefatura vigente en ese rango de fechas." });
                case ResultadoJefatura.UnidadInvalida:
                    return CatalogosEndpoints.Invalido("unidadId", "La unidad no existe.");
                case ResultadoJefatura.PersonaInvalida:
                    return CatalogosEndpoints.Invalido("personaId", "La persona no existe.");
                case ResultadoJefatura.DatosInvalidos:
                    return CatalogosEndpoints.Invalido("observacion", "La observaci\u00f3n no puede exceder 500 caracteres.");
                case ResultadoJefatura.RangoInvalido:
                    return CatalogosEndpoints.Invalido("hasta", "La fecha final debe ser posterior a la inicial.");
            }
            var j = (await repo.HistoriaAsync(ctx.InstitucionId!.Value, id, ct))
                .Last(x => x.PersonaId == a.PersonaId && x.VigenciaDesde == a.Desde);
            return Results.Created($"/organigrama/unidades/{id}/jefaturas", Dto(j));
        });

        // Cerrar/anular: fija el fin de vigencia (hoy por defecto); la historia se conserva.
        g.MapDelete("/jefaturas/{id:long}", async (long id, DateOnly? hasta, IJefaturaUnidadRepositorio repo, IReloj reloj,
            ContextoInstitucionPeticion ctx, IContextoUsuario usuario, CancellationToken ct) =>
            (await repo.CerrarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId ?? 0, id, hasta ?? reloj.HoyCR(), ct)) switch
            {
                ResultadoCierreJefatura.NoExiste => Results.NotFound(),
                ResultadoCierreJefatura.RangoInvalido => CatalogosEndpoints.Invalido("hasta", "La fecha final debe ser posterior al inicio de la jefatura."),
                ResultadoCierreJefatura.Solapada => Results.Conflict(new { error = "La nueva fecha final choca con otra jefatura de la unidad." }),
                _ => Results.NoContent(),
            });
    }

    private static void MapTiposUnidad(RouteGroupBuilder g)
    {
        g.MapGet("/", async (ITipoUnidadRepositorio repo, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
            ctx.InstitucionId is { } inst
                ? Results.Ok((await repo.ListarAsync(inst, ct)).Select(Dto))
                : Results.Ok(Array.Empty<TipoUnidadDto>()));

        g.MapPost("/", async (TipoUnidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (Validar(a) is { } err) return err;
            var t = new TipoUnidad
            {
                InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(), Nombre = a.Nombre!.Trim(),
                NivelDefault = a.NivelDefault ?? 0, Orden = a.Orden ?? 0, Activo = a.Activo ?? true,
            };
            db.TiposUnidad.Add(t);
            return await Guardar(db, ct, () => Results.Created($"/organigrama/tipos-unidad/{t.Id}", Dto(t)));
        });

        g.MapPut("/{id:long}", async (long id, TipoUnidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (Validar(a) is { } err) return err;
            var t = await db.TiposUnidad.FirstOrDefaultAsync(x => x.InstitucionId == ctx.InstitucionId!.Value && x.Id == id, ct);
            if (t is null) return Results.NotFound();
            t.Codigo = a.Codigo!.Trim(); t.Nombre = a.Nombre!.Trim();
            t.NivelDefault = a.NivelDefault ?? t.NivelDefault; t.Orden = a.Orden ?? t.Orden; t.Activo = a.Activo ?? t.Activo;
            return await Guardar(db, ct, () => Results.Ok(Dto(t)));
        });

        // Baja logica: las unidades referencian el tipo.
        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            var t = await db.TiposUnidad.FirstOrDefaultAsync(x => x.InstitucionId == ctx.InstitucionId!.Value && x.Id == id, ct);
            if (t is null) return Results.NotFound();
            t.Activo = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static TipoUnidadDto Dto(TipoUnidad t) => new(t.Id, t.Codigo, t.Nombre, t.NivelDefault, t.Orden, t.Activo);

    private static IResult? Validar(TipoUnidadAlta a)
    {
        if (CatalogosEndpoints.Validar(a.Codigo, a.Nombre) is { } err) return err;
        if (a.NivelDefault is < 0 or > 20)
            return CatalogosEndpoints.Invalido("nivelDefault", "El nivel debe estar entre 0 y 20.");
        return null;
    }

    private static async Task<IResult> Guardar(Gente360DbContext db, CancellationToken ct, Func<IResult> ok)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return ok();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Ya existe un tipo de unidad con ese c\u00f3digo." });
        }
    }
}
