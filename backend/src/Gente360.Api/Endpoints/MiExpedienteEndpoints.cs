using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Infraestructura.Persistencia;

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
        JsonElement ContactosEmergencia, JsonElement Beneficiarios);

    public static void MapMiExpediente(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me").RequireAuthorization();

        g.MapGet("/persona", async (HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await personas.ObtenerAsync(p.Inst, p.PersonaId, ct) is not { } x) return Results.NotFound();
            return Results.Ok(new MiPersonaDto(
                x.Id, x.TipoIdentificacion.ToString(), x.NumeroIdentificacion, x.Nombre, x.PrimerApellido, x.SegundoApellido,
                x.FechaNacimiento, x.Correo, x.Telefono, x.Direccion, x.UnidadId, x.Estado.ToString(), x.FechaIngreso,
                x.FechaBaseAntiguedad, ComoArreglo(x.ContactosEmergenciaJson), ComoArreglo(x.BeneficiariosJson)));
        });

        g.MapGet("/expediente", async (HttpContext http, ContextoInstitucionPeticion ctx, IExpedienteConsulta consulta, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return await consulta.ObtenerResumenAsync(p.Inst, p.PersonaId, ct) is { } r ? Results.Ok(r) : Results.NotFound();
        });

        g.MapGet("/nombramientos", async (HttpContext http, ContextoInstitucionPeticion ctx, INombramientoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok((await repo.ListarAsync(p.Inst, p.PersonaId, ct)).Select(NombramientosEndpoints.Dto).ToList());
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

        // Solo documentos de confidencialidad normal: lo confidencial/reservado no sale por autoservicio.
        g.MapGet("/documentos", async (HttpContext http, ContextoInstitucionPeticion ctx, IDocumentoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var docs = await repo.ListarAsync(p.Inst, p.PersonaId, ct);
            return Results.Ok(docs.Where(d => d.Confidencialidad == NivelConfidencialidad.Normal).Select(DocumentosEndpoints.Dto).ToList());
        });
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
}
