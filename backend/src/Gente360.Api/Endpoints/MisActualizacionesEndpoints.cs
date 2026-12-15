using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de actualizacion de datos sensibles: la persona solicita el cambio, RH lo resuelve.
/// Autoridad: enlace usuario-persona. Una sola solicitud pendiente por persona.
/// </summary>
public static class MisActualizacionesEndpoints
{
    public sealed record SolicitudAlta(CambiosDatos? Cambios, string? Justificacion);

    public sealed record SolicitudActualizacionDto(long Id, long PersonaId, string Estado, JsonElement Cambios, JsonElement ValoresAnteriores,
        string? Justificacion, long SolicitadoPor, DateTimeOffset FechaCreacion, long? ResueltoPor, DateTimeOffset? FechaResolucion, string? MotivoResolucion);

    public static void MapMisActualizaciones(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/actualizaciones").RequireAuthorization();

        g.MapPost("/", async (SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            ISolicitudActualizacionRepositorio repo, IDependienteFamiliarRepositorio dependientes, IReloj reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (cambios, errores) = Validar(a.Cambios, reloj.HoyCR());
            if (cambios is null) return Invalido(errores);
            var justificacion = a.Justificacion?.Trim();
            if (justificacion is { Length: > 1000 })
                return Invalido("justificacion", "La justificaci\u00f3n no puede exceder 1000 caracteres.");
            if (await personas.ObtenerAsync(p.Inst, p.PersonaId, ct) is not { } persona) return Results.NotFound();
            if (await repo.HayPendienteAsync(p.Inst, p.PersonaId, ct))
                return Results.Conflict(new { error = "Ya tiene una solicitud de actualizaci\u00f3n pendiente." });

            var s = new SolicitudActualizacionDatos
            {
                InstitucionId = p.Inst, PersonaId = p.PersonaId,
                CambiosJson = JsonSerializer.Serialize(cambios),
                ValoresAnterioresJson = JsonSerializer.Serialize(new
                {
                    Nombre = persona.Nombre, PrimerApellido = persona.PrimerApellido, SegundoApellido = persona.SegundoApellido,
                    FechaNacimiento = persona.FechaNacimiento, TipoIdentificacion = persona.TipoIdentificacion.ToString(),
                    NumeroIdentificacion = persona.NumeroIdentificacion,
                    EstadoCivil = persona.EstadoCivil, Nacionalidad = persona.Nacionalidad, Sexo = persona.Sexo,
                    Dependientes = (await dependientes.ListarActivosAsync(p.Inst, p.PersonaId, ct))
                        .Select(d => new DependienteDatos(d.Nombre, d.TipoIdentificacion, d.NumeroIdentificacion, d.Parentesco,
                            d.FechaNacimiento, d.EsCargaFamiliar, d.TieneDiscapacidad)).ToList(),
                }),
                Justificacion = string.IsNullOrEmpty(justificacion) ? null : justificacion,
                Estado = EstadoSolicitudActualizacion.Solicitada, SolicitadoPor = p.ActorId, FechaCreacion = DateTimeOffset.UtcNow,
            };
            await repo.CrearAsync(s, p.ActorId, ct);
            return Results.Ok(Dto(s));
        });

        g.MapGet("/", async (HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudActualizacionRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok((await repo.ListarDePersonaAsync(p.Inst, p.PersonaId, ct)).Select(Dto).ToList());
        });

        g.MapPost("/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudActualizacionRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await repo.ObtenerAsync(p.Inst, id, ct) is not { } s || s.PersonaId != p.PersonaId) return Results.NotFound();
            if (s.Estado != EstadoSolicitudActualizacion.Solicitada)
                return Results.Conflict(new { error = $"Solo se puede cancelar una solicitud Solicitada (estado actual: {s.Estado})." });
            s.Estado = EstadoSolicitudActualizacion.Cancelada;
            await repo.ResolverAsync(s, "actualizacion_cancelada", p.ActorId, ct);
            return Results.Ok(Dto(s));
        });
    }

    internal static SolicitudActualizacionDto Dto(SolicitudActualizacionDatos s)
    {
        // El Clone() conserva el valor fuera del JsonDocument, asi que disponer el documento origen es seguro.
        using var cambios = JsonDocument.Parse(s.CambiosJson);
        using var anteriores = JsonDocument.Parse(s.ValoresAnterioresJson);
        return new(s.Id, s.PersonaId, s.Estado.ToString(),
            cambios.RootElement.Clone(), anteriores.RootElement.Clone(),
            s.Justificacion, s.SolicitadoPor, s.FechaCreacion, s.ResueltoPor, s.FechaResolucion, s.MotivoResolucion);
    }

    /// <summary>Errores de validacion como 422 (ValidationProblem por defecto responde 400).</summary>
    internal static IResult Invalido(IDictionary<string, string[]> errores) => Results.ValidationProblem(errores, statusCode: StatusCodes.Status422UnprocessableEntity);

    internal static IResult Invalido(string campo, string mensaje) => Invalido(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static readonly string[] TiposIdentificacion = ["Cedula", "Dimex", "Pasaporte"];

    /// <summary>Valida y normaliza (trim) los cambios. Devuelve null + errores si algo falla.</summary>
    internal static (CambiosDatos? Cambios, Dictionary<string, string[]> Errores) Validar(CambiosDatos? c, DateOnly hoy)
    {
        var e = new Dictionary<string, string[]>();
        if (c is null
            || (c.Nombre is null && c.PrimerApellido is null && c.SegundoApellido is null && c.FechaNacimiento is null
                && c.TipoIdentificacion is null && c.NumeroIdentificacion is null && c.ContactosEmergencia is null && c.Beneficiarios is null
                && c.EstadoCivil is null && c.Nacionalidad is null && c.Sexo is null && c.Dependientes is null))
        {
            e["cambios"] = ["Debe indicar al menos un dato a cambiar."];
            return (null, e);
        }

        string? Texto(string campo, string? v, int max)
        {
            if (v is null) return null;
            var t = v.Trim();
            if (t.Length == 0 || t.Length > max) e[campo] = [$"El valor es obligatorio y no puede exceder {max} caracteres."];
            return t;
        }

        var nombre = Texto("nombre", c.Nombre, 100);
        var primer = Texto("primerApellido", c.PrimerApellido, 100);
        var segundo = Texto("segundoApellido", c.SegundoApellido, 100);
        var numero = Texto("numeroIdentificacion", c.NumeroIdentificacion, 50);

        string? tipo = null;
        if (c.TipoIdentificacion is not null)
        {
            tipo = TiposIdentificacion.FirstOrDefault(t => string.Equals(t, c.TipoIdentificacion.Trim(), StringComparison.OrdinalIgnoreCase));
            if (tipo is null) e["tipoIdentificacion"] = ["El tipo de identificaci\u00f3n debe ser Cedula, Dimex o Pasaporte."];
        }

        if (c.FechaNacimiento is { } fn && (fn <= new DateOnly(1900, 1, 1) || fn > hoy))
            e["fechaNacimiento"] = ["La fecha de nacimiento no es v\u00e1lida."];

        List<ContactoEmergencia>? contactos = null;
        if (c.ContactosEmergencia is not null)
        {
            contactos = [];
            if (c.ContactosEmergencia.Count > 20) e["contactosEmergencia"] = ["No puede indicar m\u00e1s de 20 contactos."];
            foreach (var x in c.ContactosEmergencia)
            {
                var n = x?.Nombre?.Trim() ?? ""; var pa = x?.Parentesco?.Trim() ?? ""; var t = x?.Telefono?.Trim() ?? "";
                if (n.Length is 0 or > 150 || pa.Length is 0 or > 60 || t.Length is 0 or > 40)
                {
                    e["contactosEmergencia"] = ["Cada contacto requiere nombre, parentesco y tel\u00e9fono v\u00e1lidos."];
                    break;
                }
                contactos.Add(new ContactoEmergencia(n, pa, t));
            }
        }

        List<Beneficiario>? benef = null;
        if (c.Beneficiarios is not null)
        {
            benef = [];
            if (c.Beneficiarios.Count > 20) e["beneficiarios"] = ["No puede indicar m\u00e1s de 20 beneficiarios."];
            foreach (var x in c.Beneficiarios)
            {
                var n = x?.Nombre?.Trim() ?? ""; var i = x?.Identificacion?.Trim() ?? ""; var pa = x?.Parentesco?.Trim() ?? "";
                if (n.Length is 0 or > 150 || i.Length is 0 or > 50 || pa.Length is 0 or > 60 || x!.Porcentaje is < 0 or > 100)
                {
                    e["beneficiarios"] = ["Cada beneficiario requiere nombre, identificaci\u00f3n, parentesco y un porcentaje entre 0 y 100."];
                    break;
                }
                benef.Add(new Beneficiario(n, i, pa, x.Porcentaje));
            }
        }

        string? Catalogo(string campo, string? v, IReadOnlyList<string> validos, string etiqueta)
        {
            if (v is null) return null;
            var m = validos.FirstOrDefault(x => string.Equals(x, v.Trim(), StringComparison.OrdinalIgnoreCase));
            if (m is null) e[campo] = [$"{etiqueta} no es v\u00e1lido."];
            return m;
        }

        var estadoCivil = Catalogo("estadoCivil", c.EstadoCivil, EstadoCivil.Validos, "El estado civil");
        var sexo = Catalogo("sexo", c.Sexo, Sexo.Validos, "El sexo");
        var nacionalidad = Texto("nacionalidad", c.Nacionalidad, 60);

        List<DependienteDatos>? deps = null;
        if (c.Dependientes is not null)
        {
            deps = [];
            if (c.Dependientes.Count > 30) e["dependientes"] = ["No puede indicar m\u00e1s de 30 dependientes."];
            foreach (var x in c.Dependientes)
            {
                var n = x?.Nombre?.Trim() ?? ""; var ti = x?.TipoIdentificacion?.Trim() ?? ""; var ni = x?.NumeroIdentificacion?.Trim() ?? "";
                var pa = Parentesco.Validos.FirstOrDefault(v => string.Equals(v, x?.Parentesco?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (n.Length is 0 or > 150 || ti.Length is 0 or > 30 || ni.Length is 0 or > 50 || pa is null
                    || (x!.FechaNacimiento is { } fnd && (fnd <= new DateOnly(1900, 1, 1) || fnd > hoy)))
                {
                    e["dependientes"] = ["Cada dependiente requiere nombre, tipo e identificaci\u00f3n, parentesco v\u00e1lido y una fecha de nacimiento v\u00e1lida."];
                    break;
                }
                deps.Add(new DependienteDatos(n, ti, ni, pa, x.FechaNacimiento, x.EsCargaFamiliar, x.TieneDiscapacidad));
            }
        }

        var limpio = new CambiosDatos(nombre, primer, segundo, c.FechaNacimiento, tipo, numero, contactos, benef,
            estadoCivil, nacionalidad, sexo, deps);
        if (!e.ContainsKey("beneficiarios") && !limpio.PorcentajesBeneficiariosValidos())
            e["beneficiarios"] = ["La suma de los porcentajes de los beneficiarios no puede exceder 100."];
        return e.Count > 0 ? (null, e) : (limpio, e);
    }

    private readonly record struct Contexto(long Inst, long PersonaId, long ActorId, IResult? Error);

    private static async Task<Contexto> Propia(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return new(0, 0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
            return new(0, 0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } personaId)
            return new(0, 0, 0, Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
        return new(inst, personaId, actor.Id, null);
    }
}
