using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>Expediente: persona y directorio. Lectura = personas.ver; alta/edicion = personas.editar.</summary>
public static class PersonasEndpoints
{
    public const string Recurso = "personas";
    private const int MaxJsonBytes = 64 * 1024;
    private const int TamanoMaximo = 100;
    private const int PaginaMaxima = 1_000_000;
    private const int MaxLongitudBusqueda = 100;
    private const int MaxPalabrasBusqueda = 5;

    public sealed record PersonaAlta(
        string? TipoIdentificacion, string? NumeroIdentificacion, string? Nombre, string? PrimerApellido,
        string? SegundoApellido, DateOnly? FechaNacimiento, string? Correo, string? Telefono, string? Direccion,
        long? UnidadId, DateOnly? FechaIngreso, DateOnly? FechaBaseAntiguedad,
        JsonElement? ContactosEmergencia, JsonElement? Beneficiarios, JsonElement? CamposAdicionales,
        string? EstadoCivil = null, string? Nacionalidad = null, string? Sexo = null);

    public sealed record PersonaDto(
        long Id, string TipoIdentificacion, string NumeroIdentificacion, string Nombre, string PrimerApellido,
        string? SegundoApellido, DateOnly? FechaNacimiento, string? Correo, string? Telefono, string? Direccion,
        long? UnidadId, string Estado, DateOnly FechaIngreso, DateOnly FechaBaseAntiguedad,
        JsonElement ContactosEmergencia, JsonElement Beneficiarios, JsonElement CamposAdicionales,
        string? EstadoCivil, string? Nacionalidad, string? Sexo, string? FotoUrl = null);

    public sealed record PaginaDto(IReadOnlyList<PersonaDto> Items, int Total, int Pagina, int Tamano);

    public static void MapPersonas(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas").RequireAuthorization();

        g.MapGet("/", async (HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio repo,
            IAlcancePoblacion alcancePob, Gente360DbContext db,
            string? q, string? estado, long? unidadId, int? pagina, int? tamano, CancellationToken ct) =>
        {
            if (await PuedeVer(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            EstadoPersona? est = null;
            if (!string.IsNullOrWhiteSpace(estado))
            {
                if (!Enum.TryParse<EstadoPersona>(estado, true, out var e) || !Enum.IsDefined(e))
                    return Invalido("estado", "El estado no es v\u00e1lido (Preingreso, Activo, Pasivo).");
                est = e;
            }
            if (q?.Length > MaxLongitudBusqueda)
                return Invalido("q", "La b\u00fasqueda admite como m\u00e1ximo 100 caracteres.");
            if (q is not null && q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > MaxPalabrasBusqueda)
                return Invalido("q", "La b\u00fasqueda admite como m\u00e1ximo 5 palabras.");
            var pag = Math.Clamp(pagina ?? 1, 1, PaginaMaxima);
            var tam = Math.Clamp(tamano ?? 20, 1, TamanoMaximo);
            var alcance = await alcancePob.ResolverAsync(actor, ctx.InstitucionId!.Value, ct);
            var r = await repo.BuscarAsync(ctx.InstitucionId!.Value,
                new FiltroPersonas(q, est, unidadId, pag, tam, alcance.UnidadIds), ct);
            var conFoto = await TiposDocumentalesPersona.ConFotoAsync(db, ctx.InstitucionId!.Value, r.Items.Select(i => i.Id).ToList(), ct);
            return Results.Ok(new PaginaDto(r.Items.Select(i => Dto(i, conFoto.Contains(i.Id))).ToList(), r.Total, r.Pagina, r.Tamano));
        });

        g.MapGet("/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio repo, IAlcancePoblacion alcancePob, Gente360DbContext db, CancellationToken ct) =>
        {
            if (await PuedeVer(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            // Fuera de la poblacion visible = 404 (no se revela la existencia).
            var alcance = await alcancePob.ResolverAsync(actor, ctx.InstitucionId!.Value, ct);
            return await repo.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is { } p && alcance.Permite(p.UnidadId)
                ? Results.Ok(Dto(p, (await TiposDocumentalesPersona.ConFotoAsync(db, ctx.InstitucionId!.Value, [p.Id], ct)).Count > 0)) : Results.NotFound();
        });

        g.MapPost("/", async (PersonaAlta a, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio repo,
            IReloj reloj, IContextoUsuario usuario, Gente360DbContext db, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var (persona, error) = Validar(a, reloj);
            if (error is not null) return error;
            var inst = ctx.InstitucionId!.Value;
            var (resultado, guardada) = await repo.AltaOReingresoAsync(inst, usuario.UsuarioId, persona!, a.FechaBaseAntiguedad, ct);
            return resultado switch
            {
                ResultadoAlta.Creada => Results.Created($"/personas/{guardada!.Id}", Dto(guardada)),
                ResultadoAlta.Reabierta => Results.Ok(Dto(guardada!, (await TiposDocumentalesPersona.ConFotoAsync(db, inst, [guardada!.Id], ct)).Count > 0)),
                ResultadoAlta.UnidadInvalida => Invalido("unidadId", "La unidad no existe en esta instituci\u00f3n."),
                _ => Results.Conflict(new { error = "Ya existe un expediente activo con esa identificaci\u00f3n." }),
            };
        });
    }

    /// <summary>Actor con personas.ver dentro de la institucion del contexto (null = sin permiso).</summary>
    private static async Task<Usuario?> PuedeVer(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, "ver") ? actor : null;
    }

    private static async Task<bool> Puede(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return false; // los expedientes siempre viven dentro de una institucion
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion);
    }

    private static (Persona? Persona, IResult? Error) Validar(PersonaAlta a, IReloj reloj)
    {
        if (!Enum.TryParse<TipoIdentificacion>(a.TipoIdentificacion, true, out var tipo) || !Enum.IsDefined(tipo))
            return (null, Invalido("tipoIdentificacion", "El tipo de identificaci\u00f3n no es v\u00e1lido (Cedula, Dimex, Pasaporte)."));
        if (string.IsNullOrWhiteSpace(a.NumeroIdentificacion) || a.NumeroIdentificacion.Trim().Length > 50)
            return (null, Invalido("numeroIdentificacion", "La identificaci\u00f3n es obligatoria (m\u00e1ximo 50 caracteres)."));
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return (null, Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres)."));
        if (string.IsNullOrWhiteSpace(a.PrimerApellido) || a.PrimerApellido.Trim().Length > 200)
            return (null, Invalido("primerApellido", "El primer apellido es obligatorio (m\u00e1ximo 200 caracteres)."));
        if (a.SegundoApellido?.Length > 200) return (null, Invalido("segundoApellido", "M\u00e1ximo 200 caracteres."));
        if (a.Correo?.Length > 200) return (null, Invalido("correo", "M\u00e1ximo 200 caracteres."));
        if (a.Telefono?.Length > 50) return (null, Invalido("telefono", "M\u00e1ximo 50 caracteres."));
        if (a.Direccion?.Length > 500) return (null, Invalido("direccion", "M\u00e1ximo 500 caracteres."));
        var estadoCivil = string.IsNullOrWhiteSpace(a.EstadoCivil) ? null : a.EstadoCivil.Trim();
        if (estadoCivil is not null && !EstadoCivil.Validos.Contains(estadoCivil))
            return (null, Semantico("estadoCivil", "El estado civil no es v\u00e1lido."));
        var sexo = string.IsNullOrWhiteSpace(a.Sexo) ? null : a.Sexo.Trim();
        if (sexo is not null && !Sexo.Validos.Contains(sexo))
            return (null, Semantico("sexo", "El sexo no es v\u00e1lido."));
        var nacionalidad = string.IsNullOrWhiteSpace(a.Nacionalidad) ? null : a.Nacionalidad.Trim();
        if (nacionalidad?.Length > 60) return (null, Semantico("nacionalidad", "M\u00e1ximo 60 caracteres."));

        var contactos = Json(a.ContactosEmergencia, JsonValueKind.Array, "[]", "contactosEmergencia", out var e1);
        if (e1 is not null) return (null, e1);
        var beneficiarios = Json(a.Beneficiarios, JsonValueKind.Array, "[]", "beneficiarios", out var e2);
        if (e2 is not null) return (null, e2);
        var adicionales = Json(a.CamposAdicionales, JsonValueKind.Object, "{}", "camposAdicionales", out var e3);
        if (e3 is not null) return (null, e3);

        var ingreso = a.FechaIngreso ?? reloj.HoyCR();
        return (new Persona
        {
            TipoIdentificacion = tipo,
            NumeroIdentificacion = a.NumeroIdentificacion.Trim().ToUpperInvariant(),
            Nombre = a.Nombre.Trim(),
            PrimerApellido = a.PrimerApellido.Trim(),
            SegundoApellido = a.SegundoApellido?.Trim(),
            FechaNacimiento = a.FechaNacimiento,
            Correo = a.Correo?.Trim(),
            Telefono = a.Telefono?.Trim(),
            Direccion = a.Direccion?.Trim(),
            EstadoCivil = estadoCivil,
            Nacionalidad = nacionalidad,
            Sexo = sexo,
            UnidadId = a.UnidadId,
            Estado = EstadoPersona.Activo,
            FechaIngreso = ingreso,
            FechaBaseAntiguedad = a.FechaBaseAntiguedad ?? ingreso,
            ContactosEmergenciaJson = contactos!,
            BeneficiariosJson = beneficiarios!,
            CamposAdicionalesJson = adicionales!,
        }, null);
    }

    private static string? Json(JsonElement? valor, JsonValueKind forma, string porDefecto, string campo, out IResult? error)
    {
        error = null;
        if (valor is null || valor.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return porDefecto;
        if (valor.Value.ValueKind != forma)
        {
            error = Invalido(campo, forma == JsonValueKind.Array ? "Debe ser un arreglo JSON." : "Debe ser un objeto JSON.");
            return null;
        }
        var texto = valor.Value.GetRawText();
        if (System.Text.Encoding.UTF8.GetByteCount(texto) > MaxJsonBytes)
        {
            error = Invalido(campo, "El contenido excede el tama\u00f1o m\u00e1ximo (64 KB en UTF-8).");
            return null;
        }
        return texto;
    }

    private static PersonaDto Dto(Persona p, bool conFoto = false) => new(
        p.Id, p.TipoIdentificacion.ToString(), p.NumeroIdentificacion, p.Nombre, p.PrimerApellido, p.SegundoApellido,
        p.FechaNacimiento, p.Correo, p.Telefono, p.Direccion, p.UnidadId, p.Estado.ToString(), p.FechaIngreso,
        p.FechaBaseAntiguedad, Parse(p.ContactosEmergenciaJson), Parse(p.BeneficiariosJson), Parse(p.CamposAdicionalesJson),
        p.EstadoCivil, p.Nacionalidad, p.Sexo, conFoto ? TiposDocumentalesPersona.Ruta(p.Id) : null);

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static IResult Semantico(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] },
            statusCode: StatusCodes.Status422UnprocessableEntity);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
