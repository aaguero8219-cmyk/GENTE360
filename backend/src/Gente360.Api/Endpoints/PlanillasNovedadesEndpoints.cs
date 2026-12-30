using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Novedades de planilla (Inc 33.2, HU-PLA-07 y 09). Se montan DENTRO del grupo /planillas (autenticacion -> modulo activo ->
/// planilla.ver). Las sincronizadas de Gente 360 entran como Recibida y no se editan ni se anulan; las manuales (concepto de
/// pago general y monto o cantidad) se registran con planilla.calcular y las aprueba o rechaza otra persona con
/// planilla.revisar (R6), nunca sobre sus propios datos (403, y el trigger impedir_resolver_propio en la BD). La propuesta la
/// anula calcular; la aprobada solo revisar, y nadie anula lo propio (impedir_anular_propio); queda quien anulo (anulada_por). Se resuelven en esta pantalla, no en la bandeja Por revisar. Montos y cantidades viajan como texto con punto decimal; la bitacora lleva ids y el codigo del
/// concepto, nunca montos ni cantidades.
/// </summary>
public static class PlanillasNovedadesEndpoints
{
    public sealed record NovedadDto(long Id, long PersonaId, string Persona, string Origen, string OrigenId, int Version, string Tipo,
        DateOnly FechaRige, JsonElement Detalle, long? ConceptoId, string? Monto, string? Cantidad, string Estado, string? Mensaje,
        long? RegistradoPor);

    public sealed record RegistroNovedad(long? PersonaId, long? ConceptoId, DateOnly? FechaRige, string? Monto, string? Cantidad, string? Motivo);

    private const string Entidad = "novedad_planilla";
    private const int MotivoMax = 500;
    private const decimal MontoMax = 9999999999999999.99m;
    private const decimal CantidadMax = 9999999.99m;

    public static void MapPlanillasNovedades(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/novedades", ListarAsync);
        // Anular decide el permiso segun el estado: la propuesta la retira calcular; la aprobada (doble control) solo revisar.
        planillas.MapPost("/novedades/{id:long}/anular", AnularAsync);

        var calcular = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "calcular");
        calcular.MapPost("/novedades", RegistrarAsync);
        calcular.MapPost("/novedades/sincronizar", SincronizarAsync);

        var revisar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "revisar");
        revisar.MapPost("/novedades/{id:long}/aprobar", AprobarAsync);
        revisar.MapPost("/novedades/{id:long}/rechazar", RechazarAsync);
    }

    private static string Texto2(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static string NombreCompleto(string nombre, string apellido1, string? apellido2) =>
        string.Join(' ', new[] { nombre, apellido1, apellido2 }.Where(x => !string.IsNullOrWhiteSpace(x)));

    internal static NovedadDto Mapear(NovedadPlanilla n, string persona)
    {
        using var detalle = JsonDocument.Parse(string.IsNullOrWhiteSpace(n.DetalleJson) ? "{}" : n.DetalleJson);
        return new NovedadDto(n.Id, n.PersonaId, persona, n.Origen.ToString(), n.OrigenId, n.Version, n.Tipo.ToString(), n.FechaRige,
            detalle.RootElement.Clone(), n.ConceptoId, n.Monto is { } m ? Texto2(m) : null, n.Cantidad is { } c ? Texto2(c) : null,
            n.Estado.ToString(), n.Mensaje, n.RegistradoPor);
    }

    private static async Task<Dictionary<long, string>> NombresAsync(Gente360DbContext gente, long inst, IReadOnlyCollection<long> ids, CancellationToken ct) =>
        (await gente.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido }).ToListAsync(ct))
        .ToDictionary(p => p.Id, p => NombreCompleto(p.Nombre, p.PrimerApellido, p.SegundoApellido));

    private static async Task<string> NombreAsync(Gente360DbContext gente, long inst, long personaId, CancellationToken ct) =>
        (await NombresAsync(gente, inst, [personaId], ct)).GetValueOrDefault(personaId, "");

    private static bool TryDecimal2(string? texto, decimal max, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        if (!decimal.TryParse(texto.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor))
            return false;
        return valor == Math.Round(valor, 2) && Math.Abs(valor) <= max;
    }

    private static async Task<IResult> ListarAsync(DateOnly? desde, DateOnly? hasta, long? personaId, string? estado, IContextoInstitucion ctx,
        Gente360DbContext gente, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        EstadoNovedad? filtroEstado = null;
        if (!string.IsNullOrWhiteSpace(estado))
        {
            if (!Enum.GetNames<EstadoNovedad>().Contains(estado, StringComparer.Ordinal))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["estado"] = [$"Estado desconocido. Valores: {string.Join(", ", Enum.GetNames<EstadoNovedad>())}."],
                });
            filtroEstado = Enum.Parse<EstadoNovedad>(estado);
        }

        var q = db.Novedades.AsNoTracking().Where(x => x.InstitucionId == inst);
        if (desde is { } d) q = q.Where(x => x.FechaRige >= d);
        if (hasta is { } h) q = q.Where(x => x.FechaRige <= h);
        if (personaId is { } p) q = q.Where(x => x.PersonaId == p);
        if (filtroEstado is { } e) q = q.Where(x => x.Estado == e);
        var lista = await q.OrderByDescending(x => x.FechaRige).ThenByDescending(x => x.Id).ToListAsync(ct);

        var nombres = await NombresAsync(gente, inst, lista.Select(x => x.PersonaId).Distinct().ToList(), ct);
        return Results.Ok(lista.Select(x => Mapear(x, nombres.GetValueOrDefault(x.PersonaId, ""))));
    }

    private static async Task<IResult> RegistrarAsync(RegistroNovedad cuerpo, IContextoInstitucion ctx, Gente360DbContext gente,
        PlanillasDbContext db, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var errores = new Dictionary<string, string[]>();
        if (cuerpo.PersonaId is null) errores["personaId"] = ["La persona es obligatoria."];
        if (cuerpo.ConceptoId is null) errores["conceptoId"] = ["El concepto de pago es obligatorio."];
        if (cuerpo.FechaRige is null) errores["fechaRige"] = ["La fecha de rige es obligatoria."];
        decimal? monto = null, cantidad = null;
        var hayMonto = !string.IsNullOrWhiteSpace(cuerpo.Monto);
        var hayCantidad = !string.IsNullOrWhiteSpace(cuerpo.Cantidad);
        if (hayMonto == hayCantidad)
            errores["monto"] = ["Indique el monto o la cantidad, uno de los dos."];
        else if (hayMonto)
        {
            if (!TryDecimal2(cuerpo.Monto, MontoMax, out var m) || m <= 0)
                errores["monto"] = ["El monto debe ser mayor que cero, con punto decimal y hasta dos decimales."];
            else monto = m;
        }
        else
        {
            if (!TryDecimal2(cuerpo.Cantidad, CantidadMax, out var c) || c <= 0)
                errores["cantidad"] = ["La cantidad debe ser mayor que cero, con punto decimal y hasta dos decimales."];
            else cantidad = c;
        }
        var motivo = cuerpo.Motivo?.Trim() ?? "";
        if (motivo.Length == 0 || motivo.Length > MotivoMax)
            errores["motivo"] = [$"El motivo es obligatorio (m\u00e1ximo {MotivoMax} caracteres)."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);
        var personaId = cuerpo.PersonaId!.Value;

        // Gente 360 (otro contexto) se lee antes de tocar planilla: una conexion a la vez.
        if (!(await NombresAsync(gente, inst, [personaId], ct)).TryGetValue(personaId, out var persona)) return Results.NotFound();

        var concepto = await db.Conceptos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cuerpo.ConceptoId!.Value && x.InstitucionId == inst, ct);
        if (concepto is null) return Results.NotFound();
        // R7: solo conceptos de pago de origen general (los mismos que admiten un plus); la BD lo impone con una FK.
        if (concepto.Naturaleza != NaturalezaConcepto.Pago || concepto.Origen != OrigenConcepto.General)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["conceptoId"] = ["Una novedad manual solo admite un concepto de pago de origen general (nunca el de carrera profesional)."],
            });

        var n = new NovedadPlanilla
        {
            InstitucionId = inst, PersonaId = personaId, Origen = OrigenNovedad.Manual, OrigenId = Guid.NewGuid().ToString("N"), Version = 1,
            Huella = "", Tipo = TipoNovedadPlanilla.PagoManual, FechaRige = cuerpo.FechaRige!.Value,
            DetalleJson = JsonSerializer.Serialize(new { motivo }), ConceptoId = concepto.Id, Monto = monto, Cantidad = cantidad,
            Estado = EstadoNovedad.Propuesta, RegistradoPor = actor, RegistradoEn = reloj.GetUtcNow(),
        };
        db.Novedades.Add(n);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["conceptoId"] = ["Una novedad manual solo admite un concepto de pago de origen general."],
            });
        }

        await bitacora.Registrar("novedad_registrada", Entidad, Id(n.Id), JsonSerializer.Serialize(new { personaId, concepto = concepto.Codigo }), ct);
        return Results.Created("/planillas/novedades", Mapear(n, persona));
    }

    private static async Task<IResult> SincronizarAsync(SincronizadorNovedadesPlanilla sincronizador, IContextoInstitucion ctx,
        IBitacoraServicio bitacora, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var r = await sincronizador.SincronizarAsync(inst, ct);
        await bitacora.Registrar("novedades_sincronizadas", Entidad, null, JsonSerializer.Serialize(r), ct);
        return Results.Ok(r);
    }

    private static IResult MismaPersona() =>
        PlanillasInsumosComun.Prohibido("misma_persona", "Quien registra una novedad no puede aprobarla ni rechazarla: debe resolverla otra persona.");

    private static IResult DatosPropios(string accion) =>
        PlanillasInsumosComun.Prohibido("datos_propios", $"Debe {accion}la otra persona: la novedad es sobre sus propios datos.");

    private static IResult NoResoluble() => Results.Conflict(new
    {
        codigo = "novedad_no_resoluble",
        mensaje = "Solo se aprueba o rechaza una novedad manual propuesta.",
    });

    private static async Task<NovedadPlanilla?> BloquearAsync(PlanillasDbContext db, long id, long inst, CancellationToken ct) =>
        (await db.Novedades
            .FromSql($"SELECT * FROM planilla.novedad_planilla WHERE id = {id} AND institucion_id = {inst} FOR UPDATE")
            .AsTracking().ToListAsync(ct)).SingleOrDefault();

    private static Task<IResult> AprobarAsync(long id, HttpContext http, IContextoInstitucion ctx, Gente360DbContext gente, PlanillasDbContext db,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct) =>
        ResolverAsync(id, EstadoNovedad.Aprobada, "novedad_aprobada", http, ctx, gente, db, bitacora, reloj, ct);

    private static Task<IResult> RechazarAsync(long id, HttpContext http, IContextoInstitucion ctx, Gente360DbContext gente, PlanillasDbContext db,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct) =>
        ResolverAsync(id, EstadoNovedad.Rechazada, "novedad_rechazada", http, ctx, gente, db, bitacora, reloj, ct);

    /// <summary>
    /// Resuelve una novedad manual propuesta: fila de ESTA institucion bloqueada FOR UPDATE, aun Propuesta y de otra persona.
    /// 403 si la novedad es sobre la propia persona de quien resuelve; 23514 (dos personas o transicion invalida en el trigger)
    /// responde 409 sin cambiar nada.
    /// </summary>
    private static async Task<IResult> ResolverAsync(long id, EstadoNovedad destino, string accion, HttpContext http, IContextoInstitucion ctx,
        Gente360DbContext gente, PlanillasDbContext db, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var usuario = await ActorHelper.CargarAsync(http, ct);
        if (usuario is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = usuario.Id;
        var inst = ctx.InstitucionId!.Value;
        var previo = await db.Novedades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (previo is null) return Results.NotFound();
        if (usuario.PersonaId == previo.PersonaId) return DatosPropios("resolver");
        if (previo.Origen != OrigenNovedad.Manual || previo.Estado != EstadoNovedad.Propuesta) return NoResoluble();
        if (previo.RegistradoPor == actor) return MismaPersona();
        var persona = await NombreAsync(gente, inst, previo.PersonaId, ct);

        NovedadPlanilla n;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearAsync(db, id, inst, ct);
            if (bloqueada is null || bloqueada.Estado != EstadoNovedad.Propuesta) return NoResoluble();
            n = bloqueada;
            if (n.RegistradoPor == actor) return MismaPersona();
            n.Estado = destino;
            n.ResueltoPor = actor;
            n.ResueltoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PlanillasInsumosComun.EsConflicto(ex))
        {
            return NoResoluble();
        }

        await bitacora.Registrar(accion, Entidad, Id(n.Id), JsonSerializer.Serialize(new { personaId = n.PersonaId, concepto = await CodigoConceptoAsync(db, n, inst, ct) }), ct);
        return Results.Ok(Mapear(n, persona));
    }

    /// <summary>
    /// Anula una novedad manual propuesta o aprobada (nada se borra: queda con anulada_en y anulada_por). La propuesta la retira
    /// planilla.calcular; la aprobada ya paso por dos personas, asi que deshacerla exige planilla.revisar. Nadie anula una novedad
    /// sobre sus propios datos (403, y el trigger impedir_anular_propio en la BD). Las recibidas de Gente 360 no se anulan.
    /// </summary>
    private static async Task<IResult> AnularAsync(long id, HttpContext http, IContextoInstitucion ctx, IAutorizacion autorizacion,
        Gente360DbContext gente, PlanillasDbContext db, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var usuario = await ActorHelper.CargarAsync(http, ct);
        if (usuario is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        bool Puede(string accion) => autorizacion.Puede(usuario, RecursosReservados.Planilla, accion);
        if (!Puede("calcular") && !Puede("revisar")) return Results.StatusCode(StatusCodes.Status403Forbidden);

        var inst = ctx.InstitucionId!.Value;
        var previo = await db.Novedades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (previo is null) return Results.NotFound();
        if (usuario.PersonaId == previo.PersonaId) return DatosPropios("anular");
        var persona = await NombreAsync(gente, inst, previo.PersonaId, ct);

        NovedadPlanilla n;
        string estadoAnterior;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearAsync(db, id, inst, ct);
            if (bloqueada is null) return Results.NotFound();
            if (bloqueada.Origen != OrigenNovedad.Manual || bloqueada.Estado is not (EstadoNovedad.Propuesta or EstadoNovedad.Aprobada))
                return NoAnulable();
            // El permiso se decide sobre la fila bloqueada: el estado no cambia hasta el commit.
            if (!Puede(bloqueada.Estado == EstadoNovedad.Aprobada ? "revisar" : "calcular"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            n = bloqueada;
            estadoAnterior = n.Estado.ToString();
            n.Estado = EstadoNovedad.Anulada;
            n.AnuladaEn = reloj.GetUtcNow();
            n.AnuladaPor = usuario.Id;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PlanillasInsumosComun.EsConflicto(ex))
        {
            return NoAnulable();
        }

        await bitacora.Registrar("novedad_anulada", Entidad, Id(n.Id), JsonSerializer.Serialize(new
        {
            personaId = n.PersonaId, concepto = await CodigoConceptoAsync(db, n, inst, ct), estadoAnterior, anuladaPor = n.AnuladaPor,
        }), ct);
        return Results.Ok(Mapear(n, persona));
    }

    private static IResult NoAnulable() => Results.Conflict(new
    {
        codigo = "novedad_no_anulable",
        mensaje = "Solo se anula una novedad manual propuesta o aprobada; las recibidas de Gente 360 se corrigen en su origen.",
    });

    private static async Task<string?> CodigoConceptoAsync(PlanillasDbContext db, NovedadPlanilla n, long inst, CancellationToken ct) =>
        n.ConceptoId is { } c
            ? await db.Conceptos.AsNoTracking().Where(x => x.Id == c && x.InstitucionId == inst).Select(x => x.Codigo).FirstOrDefaultAsync(ct)
            : null;
}
