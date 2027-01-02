using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio del expediente: el funcionario consulta su propio expediente. Sin permiso extra: la autoridad es el
/// enlace usuario-persona (Usuario.PersonaId). Reutiliza los servicios de lectura de RH pasando siempre la persona propia.
/// </summary>
public static class MiExpedienteEndpoints
{
    public sealed record MiPersonaDto(
        long Id, string TipoIdentificacion, string NumeroIdentificacion,
        string Nombre, string PrimerApellido, string? SegundoApellido, DateOnly? FechaNacimiento,
        string? Correo, string? Telefono, string? Direccion,
        long? UnidadId, string Estado, DateOnly FechaIngreso, DateOnly FechaBaseAntiguedad,
        JsonElement ContactosEmergencia, JsonElement Beneficiarios,
        string? EstadoCivil, string? Nacionalidad, string? Sexo);

    public sealed record ContactoAlta(string? Correo, string? Telefono, string? Direccion);

    public static void MapMiExpediente(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me").RequireAuthorization();

        g.MapGet("/persona", async (HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await personas.ObtenerAsync(p.Inst, p.PersonaId, ct) is not { } x) return Results.NotFound();
            return Results.Ok(MiPersona(x));
        });

        // Solo lectura de la propia condicion: la autoridad es el enlace usuario-persona; no se acepta id externo ni escritura.
        g.MapGet("/discapacidad", async (HttpContext http, ContextoInstitucionPeticion ctx, ICondicionDiscapacidadRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return await repo.ObtenerDePersonaAsync(p.Inst, p.PersonaId, ct) is { } c
                ? Results.Ok(DiscapacidadEndpoints.Dto(c)) : Results.NotFound();
        });

        g.MapPut("/persona/contacto", async (ContactoAlta dto, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var correo = Limpio(dto.Correo);
            var telefono = Limpio(dto.Telefono);
            var direccion = Limpio(dto.Direccion);
            if (correo is not null && (correo.Length > 200 || !CorreoValido(correo)))
                return Results.BadRequest(new { error = "El correo no tiene un formato v\u00e1lido." });
            if (telefono is not null && telefono.Length > 40)
                return Results.BadRequest(new { error = "El tel\u00e9fono excede los 40 caracteres." });
            if (direccion is not null && direccion.Length > 300)
                return Results.BadRequest(new { error = "La direcci\u00f3n excede los 300 caracteres." });
            await personas.ActualizarContactoAsync(p.Inst, p.PersonaId, correo, telefono, direccion, p.ActorId, ct);
            if (await personas.ObtenerAsync(p.Inst, p.PersonaId, ct) is not { } x) return Results.NotFound();
            return Results.Ok(MiPersona(x));
        });

        // El conteo de documentos es el mismo de /me/documentos (RH sigue viendo el total).
        g.MapGet("/expediente", async (HttpContext http, ContextoInstitucionPeticion ctx, IExpedienteConsulta consulta, IDocumentoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await consulta.ObtenerResumenAsync(p.Inst, p.PersonaId, ct) is not { } r) return Results.NotFound();
            var visibles = (await PropiosVisiblesAsync(http, p.Inst, p.PersonaId, await repo.ListarAsync(p.Inst, p.PersonaId, ct: ct), ct)).Count;
            return Results.Ok(r with { Documentos = visibles });
        });

        g.MapGet("/nombramientos", async (HttpContext http, ContextoInstitucionPeticion ctx, INombramientoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok((await repo.ListarAsync(p.Inst, p.PersonaId, ct: ct)).Select(NombramientosEndpoints.Dto).ToList());
        });

        g.MapGet("/antiguedad", async (DateOnly? fecha, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IPeriodoNoComputableRepositorio periodos, IReloj reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await personas.ObtenerAsync(p.Inst, p.PersonaId, ct) is not { } persona) return Results.NotFound();
            var corte = fecha ?? reloj.HoyCR();
            var a = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, await periodos.ListarAsync(p.Inst, p.PersonaId, ct));
            return Results.Ok(new AntiguedadEndpoints.AntiguedadDto(p.PersonaId, persona.FechaBaseAntiguedad, corte, a.Anios, a.Meses,
                a.Semanas, a.Dias, a.DiasTotales, a.DiasNoComputables));
        });

        // Documentos normales y la propia resolucion salarial aprobada (Inc 38); el resto de lo confidencial/reservado no sale por autoservicio.
        g.MapGet("/documentos", async (HttpContext http, ContextoInstitucionPeticion ctx, IDocumentoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var docs = await repo.ListarAsync(p.Inst, p.PersonaId, ct: ct);
            return Results.Ok((await PropiosVisiblesAsync(http, p.Inst, p.PersonaId, docs, ct)).Select(DocumentosEndpoints.Dto).ToList());
        });

        // Descarga propia: la misma regla que el listado; lo demas responde 404 (no revela que existe).
        g.MapGet("/documentos/{docId:long}", async (long docId, HttpContext http, ContextoInstitucionPeticion ctx,
            IDocumentoRepositorio repo, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await repo.ObtenerAsync(p.Inst, docId, ct) is not { } doc
                || (await PropiosVisiblesAsync(http, p.Inst, p.PersonaId, [doc], ct)).Count == 0) return Results.NotFound();
            return await DocumentosEndpoints.Descargar(doc, almacen, ct);
        });
    }

    private static MiPersonaDto MiPersona(Persona x) => new(
        x.Id, x.TipoIdentificacion.ToString(), x.NumeroIdentificacion, x.Nombre, x.PrimerApellido, x.SegundoApellido,
        x.FechaNacimiento, x.Correo, x.Telefono, x.Direccion, x.UnidadId, x.Estado.ToString(), x.FechaIngreso,
        x.FechaBaseAntiguedad, ComoArreglo(x.ContactosEmergenciaJson), ComoArreglo(x.BeneficiariosJson),
        x.EstadoCivil, x.Nacionalidad, x.Sexo);

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool CorreoValido(string s)
    {
        try { return new System.Net.Mail.MailAddress(s).Address == s; }
        catch (FormatException) { return false; }
    }

    private static JsonElement ComoArreglo(string? json)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                var e = JsonSerializer.Deserialize<JsonElement>(json);
                if (e.ValueKind == JsonValueKind.Array) return e;
            }
        }
        catch (JsonException) { }
        return JsonDocument.Parse("[]").RootElement.Clone();
    }

    private readonly record struct Contexto(long Inst, long PersonaId, long ActorId, IResult? Error);

    private static async Task<Contexto> Propia(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } personaId)
            return Err(Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
        return new Contexto(inst, personaId, actor.Id, null);
    }

    private static Contexto Err(IResult r) => new(0, 0, 0, r);

    /// <summary>
    /// Documentos propios que salen por autoservicio: los de confidencialidad normal y, por decision del producto (Inc 38), la
    /// resolucion salarial firmada (tipo <c>resolucion-accion-salarial-firmada</c>) cuya accion es de esta persona y ya esta
    /// <c>Aprobada</c> (aplicada): es el aviso de su propio salario. Todo otro documento no normal (p. ej. discapacidad) sigue oculto.
    /// </summary>
    private static async Task<List<Documento>> PropiosVisiblesAsync(HttpContext http, long inst, long personaId,
        IReadOnlyList<Documento> docs, CancellationToken ct)
    {
        var propios = docs.Where(d => d.PersonaId == personaId).ToList();
        var noNormales = propios.Where(d => d.Confidencialidad != NivelConfidencialidad.Normal).ToList();
        var resoluciones = new HashSet<long>();
        if (noNormales.Count > 0)
        {
            var db = http.RequestServices.GetRequiredService<Gente360DbContext>();
            var tipoId = await db.TiposDocumentales.AsNoTracking()
                .Where(t => t.InstitucionId == inst && t.Codigo == Infraestructura.Firma.TiposDocumentalesFirma.ResolucionAccionSalarialFirmada)
                .Select(t => (long?)t.Id).FirstOrDefaultAsync(ct);
            var candidatas = noNormales.Where(d => tipoId is not null && d.TipoDocumentalId == tipoId).Select(d => d.Id).ToList();
            if (candidatas.Count > 0)
                resoluciones = (await db.SolicitudesAccionPersonal.AsNoTracking()
                    .Where(s => s.InstitucionId == inst && s.PersonaId == personaId && s.Estado == EstadoSolicitudAccion.Aprobada
                        && s.ResolucionDocumentoId != null && candidatas.Contains(s.ResolucionDocumentoId.Value))
                    .Select(s => s.ResolucionDocumentoId!.Value).ToListAsync(ct)).ToHashSet();
        }
        return propios.Where(d => d.Confidencialidad == NivelConfidencialidad.Normal || resoluciones.Contains(d.Id)).ToList();
    }
}
