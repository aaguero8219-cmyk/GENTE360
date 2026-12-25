using Gente360.Api.Seguridad;
using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Firma;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Firma;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Aprobacion del Manual de Puestos (RQ 08-09) con consolidacion del historial inmutable (RQ 08-08).
/// Requiere manual-puestos.aprobar y ademas ser el aprobador EFECTIVO (el configurado o, si esta inactivo / es el redactor, su
/// jefatura directa) o admin de la institucion. El redactor nunca aprueba su propia version salvo admin (separacion de deberes).
/// Rama step-up (usuario + clave / TOTP) o rama de firma digital RUBRICA (metodo "firma", solo si Rubrica:Habilitado): la version pasa
/// a EnFirma y el cierre autoritativo lo hace el callback de RUBRICA (CierreManualPuesto) con la MISMA consolidacion (ICierreAprobacionManual).
/// </summary>
public static class ManualPuestosAprobacionEndpoints
{
    public sealed record Motivo(string? Justificacion);

    /// <summary>Metodo de aprobacion: "stepup" (por defecto, usuario + clave/TOTP) o "firma" (firma digital RUBRICA, si esta habilitada).</summary>
    public sealed record AprobarPeticion(string? Metodo);

    public sealed record ItemBandeja(long Id, long ClasePuestoId, string CodigoClase, string NombreCargo, int Version, string Consecutivo,
        string Estado, DateTimeOffset FechaCreacion);

    public const string EntidadStepUp = "manual_puesto";
    public const string MetodoFirma = "firma";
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

        g.MapPost("/{id:long}/aprobar", async (long id, AprobarPeticion? cuerpo, HttpContext http, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IResolutorAprobadorManual resolutor, IVerificadorStepUp stepUp, ICierreAprobacionManual cierre, IOptions<RubricaOpciones> rubricaOpc,
            ISolicitudFirmaRepositorio firmas, IGeneradorManualPuestoPdf generador, TimeProvider tiempo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var d = await db.DescripcionesPuesto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return Results.NotFound();
            if (await Autorizar(db, resolutor, inst, actor, d, ct) is { } err) return err;
            var metodo = cuerpo?.Metodo?.Trim();
            var porFirma = string.Equals(metodo, MetodoFirma, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(metodo) && !porFirma && !string.Equals(metodo, "stepup", StringComparison.OrdinalIgnoreCase))
                return CatalogosEndpoints.Invalido("metodo", "El m\u00e9todo de aprobaci\u00f3n debe ser 'stepup' o 'firma'.");

            // EnFirma: la version se firma en RUBRICA; el aprobar por clic ya no resuelve (el cierre llega por el callback).
            if (d.Estado == EstadoDescripcionPuesto.EnFirma)
            {
                var firma = await db.SolicitudesFirma.AsNoTracking().Where(x => x.InstitucionId == inst && x.EntidadTipo == EntidadStepUp && x.EntidadId == id)
                    .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
                return Results.Conflict(new { error = "Esta versi\u00f3n se firma digitalmente en R\u00daBRICA; el aprobar por clic no aplica.",
                    urlFirma = UrlFirma(rubricaOpc.Value, firma) });
            }
            if (d.Estado != EstadoDescripcionPuesto.Pendiente) return NoPendiente(d.Estado);

            if (porFirma)
                return await IniciarFirma(http, db, inst, actor, d, rubricaOpc.Value, firmas, generador, tiempo, ct);

            if (await stepUp.VerificarAsync(http, actor, inst, EntidadStepUp, id, ct) is { } errStepUp) return errStepUp;
            var r = await cierre.AprobarAsync(inst, id, EstadoDescripcionPuesto.Pendiente, actor.Id, ct);
            return r.Resultado switch
            {
                ResultadoCierreManual.Cerrada => Results.Ok(new { id, estado = EstadoDescripcionPuesto.Vigente.ToString() }),
                ResultadoCierreManual.EstadoInvalido => NoPendiente(r.EstadoActual ?? EstadoDescripcionPuesto.Pendiente),
                ResultadoCierreManual.NoExiste => Results.NotFound(),
                _ => Results.Conflict(new { error = "La versi\u00f3n ya fue resuelta por otra petici\u00f3n; reintente." }),
            };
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


    /// <summary>
    /// Rama RUBRICA: genera el PDF de la version, crea el paquete (el aprobador es el firmante) ANTES de pasar a EnFirma (un fallo de
    /// RUBRICA deja la version Pendiente y sin SolicitudFirma), liga la SolicitudFirma polimorfica y recien ahi transiciona a EnFirma.
    /// No consolida: la Vigente no se toca hasta el cierre por callback. Solo si Rubrica:Habilitado (si no, 400).
    /// </summary>
    private static async Task<IResult> IniciarFirma(HttpContext http, Gente360DbContext db, long inst, Usuario actor, DescripcionPuesto d,
        RubricaOpciones opc, ISolicitudFirmaRepositorio firmas, IGeneradorManualPuestoPdf generador, TimeProvider tiempo, CancellationToken ct)
    {
        if (!opc.Habilitado || http.RequestServices.GetService<IClienteRubrica>() is not { } cliente)
            return CatalogosEndpoints.Invalido("metodo", "La firma digital no est\u00e1 habilitada para esta instituci\u00f3n; use la confirmaci\u00f3n con clave.");
        if (actor.PersonaId is not { } personaId)
            return Results.UnprocessableEntity(new { error = "No se puede enviar a firma: el aprobador no est\u00e1 ligado a una persona del expediente." });
        var persona = await db.Personas.AsNoTracking().Where(p => p.Id == personaId)
            .Select(p => new { p.NumeroIdentificacion, p.Nombre, p.PrimerApellido }).FirstOrDefaultAsync(ct);
        if (persona is null || string.IsNullOrWhiteSpace(persona.NumeroIdentificacion))
            return Results.UnprocessableEntity(new { error = "No se puede enviar a firma: el aprobador no tiene c\u00e9dula registrada." });

        var clase = await db.ClasesPuesto.AsNoTracking().Where(c => c.Id == d.ClasePuestoId).Select(c => new { c.Codigo, c.Nombre }).FirstAsync(ct);
        var items = await db.ItemsDescripcionPuesto.AsNoTracking().Where(i => i.DescripcionPuestoId == d.Id).OrderBy(i => i.Tipo).ThenBy(i => i.Orden).ToListAsync(ct);
        var pdf = generador.Generar(new ManualPuestoPdfDatos(clase.Codigo, clase.Nombre, d.Version, d.Proposito, d.ResultadosEsperados, d.ImpactoGestion,
            d.RelacionesTrabajo, d.ActivosEquipoMateriales, d.IndependenciaFuncional, d.SupervisionEjercida, d.MedioAmbiente, d.ExigenciasFisicas,
            d.PersonalACargo, d.Categoria, d.Observacion, items.Select(i => new ItemManualPdf(i.Tipo.ToString(), i.Texto)).ToList(),
            $"{persona.Nombre} {persona.PrimerApellido}".Trim()));

        // referenciaExterna = g360-{inst}-manual-{id}-{intento}; idempotencia por (sistema, referencia) en RUBRICA.
        var intento = await firmas.ContarPorEntidadAsync(inst, EntidadStepUp, d.Id, ct) + 1;
        var referencia = string.Create(CultureInfo.InvariantCulture, $"g360-{inst}-manual-{d.Id}-{intento}");
        var urlRetorno = opc.UrlRetornoBase.TrimEnd('/') + "/" + d.Id.ToString(CultureInfo.InvariantCulture);
        var cedulas = new List<string> { persona.NumeroIdentificacion.Trim() };
        var datosPaquete = new DatosPaquete($"Manual de Puestos {clase.Codigo} v{d.Version}", referencia, cedulas, urlRetorno, FechaLimite: null, Posicion: null);

        PaqueteCreado paquete;
        try
        {
            paquete = await cliente.CrearPaqueteAsync(pdf, $"manual-puesto-{clase.Codigo}-v{d.Version}.pdf", datosPaquete, ct);
        }
        catch (ErrorRubricaException ex)
        {
            var estado = ex.Estado is >= 400 and < 500 ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status502BadGateway;
            return Results.Json(new { error = "R\u00daBRICA rechaz\u00f3 la creaci\u00f3n del paquete de firma.", detalle = "No se pudo iniciar la firma digital." }, statusCode: estado);
        }

        var firma = new SolicitudFirma
        {
            InstitucionId = inst, PersonaId = personaId, Tipo = TipoFirma.ManualPuesto, ReferenciaExterna = referencia,
            CodigoRubrica = paquete.Codigo, Estado = EstadoFirma.Enviada,
            FirmantesJson = JsonSerializer.Serialize(cedulas.Select(c => new { cedula = c }).ToList()),
            EntidadTipo = EntidadStepUp, EntidadId = d.Id, FechaCreacion = tiempo.GetUtcNow(),
        };
        try { await firmas.CrearEnviadaAsync(firma, actor.Id, ct); }
        catch (DbUpdateException) { return Results.Conflict(new { error = "La versi\u00f3n ya est\u00e1 en proceso de firma." }); }

        // Reclamo atomico Pendiente -> EnFirma; AprobadoPor guarda quien inicio la firma (el cierre lo usa como autor del historial).
        var filas = await db.DescripcionesPuesto.Where(x => x.Id == d.Id && x.Estado == EstadoDescripcionPuesto.Pendiente)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoDescripcionPuesto.EnFirma).SetProperty(x => x.AprobadoPor, actor.Id), ct);
        if (filas != 1)
        {
            await firmas.MarcarCanceladaAsync(inst, firma.Id, actor.Id, ct);
            try { await cliente.CancelarAsync(paquete.Codigo, ct); } catch (ErrorRubricaException) { }
            return Results.Conflict(new { error = "La versi\u00f3n ya fue resuelta por otra petici\u00f3n; reintente." });
        }
        return Results.Ok(new { id = d.Id, estado = EstadoDescripcionPuesto.EnFirma.ToString(), urlFirma = paquete.UrlFirma, codigo = paquete.Codigo, referencia, solicitudFirmaId = firma.Id });
    }

    /// <summary>Reconstruye la urlFirma a partir del codigo del paquete (<c>{BaseUrl}/firmar/{codigo}</c>), igual que Acciones de Personal.</summary>
    private static string? UrlFirma(RubricaOpciones opc, SolicitudFirma? firma) =>
        firma?.CodigoRubrica is { } codigo && !string.IsNullOrWhiteSpace(opc.BaseUrl)
            ? opc.BaseUrl.TrimEnd('/') + "/firmar/" + codigo : null;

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
