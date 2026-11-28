using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Atestados de la persona (grados, certificaciones, capacitaciones, experiencia, idiomas). Todo nace Pendiente;
/// NO hay verificacion en este incremento. Lectura = personas.ver; alta = personas.editar.
/// </summary>
public static class AtestadosEndpoints
{
    public const string Recurso = "personas";

    /// <summary>Union de campos de los cinco tipos; cada tipo toma los que le corresponden.</summary>
    public sealed record AtestadoAlta(
        long? NivelAcademicoId, string? Titulo, long? InstitucionEducativaId, string? InstitucionNombre, long? PaisId,
        DateOnly? FechaObtencion, string? Nombre, string? EntidadEmisora, string? NumeroCertificado, DateOnly? FechaEmision,
        DateOnly? FechaVencimiento, string? EntidadOrganizadora, string? Modalidad, decimal? Horas, DateOnly? FechaInicio,
        DateOnly? FechaFin, string? Empleador, string? Puesto, bool? SectorPublico, string? Descripcion, string? Nivel,
        string? Constancia);

    public static void MapAtestados(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/atestados").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAtestadoRepositorio repo, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is null) return Results.NotFound();
            var a = await repo.ListarAsync(ctx.InstitucionId!.Value, id, ct);
            return Results.Ok(new
            {
                grados = a.Grados.Select(x => new { tipo = "grado", x.Id, x.PersonaId, x.NivelAcademicoId, x.Titulo, x.InstitucionEducativaId, x.InstitucionNombre, x.PaisId, x.FechaObtencion, estadoVerificacion = x.EstadoVerificacion.ToString() }),
                certificaciones = a.Certificaciones.Select(x => new { tipo = "certificacion", x.Id, x.PersonaId, x.Nombre, x.EntidadEmisora, x.NumeroCertificado, x.FechaEmision, x.FechaVencimiento, estadoVerificacion = x.EstadoVerificacion.ToString() }),
                capacitaciones = a.Capacitaciones.Select(x => new { tipo = "capacitacion", x.Id, x.PersonaId, x.Nombre, x.EntidadOrganizadora, modalidad = x.Modalidad.ToString(), x.Horas, x.FechaInicio, x.FechaFin, estadoVerificacion = x.EstadoVerificacion.ToString() }),
                experiencias = a.Experiencias.Select(x => new { tipo = "experiencia", x.Id, x.PersonaId, x.Empleador, x.Puesto, x.SectorPublico, x.FechaInicio, x.FechaFin, x.Descripcion, estadoVerificacion = x.EstadoVerificacion.ToString() }),
                idiomas = a.Idiomas.Select(x => new { tipo = "idioma", x.Id, x.PersonaId, x.Nombre, nivel = x.Nivel.ToString(), x.Constancia, estadoVerificacion = x.EstadoVerificacion.ToString() }),
            });
        });

        g.MapPost("/{tipo}", async (long id, string tipo, AtestadoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            switch (tipo.ToLowerInvariant())
            {
                case "grados":
                {
                    if (Vacio(a.Titulo, 300)) return Invalido("titulo", "El t\u00edtulo es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (a.InstitucionNombre?.Length > 300) return Invalido("institucionNombre", "M\u00e1ximo 300 caracteres.");
                    var x = new GradoAcademico
                    {
                        PersonaId = id, NivelAcademicoId = a.NivelAcademicoId, Titulo = a.Titulo!.Trim(),
                        InstitucionEducativaId = a.InstitucionEducativaId, InstitucionNombre = Limpio(a.InstitucionNombre),
                        PaisId = a.PaisId, FechaObtencion = a.FechaObtencion,
                    };
                    return await Guardar(repo, inst, usuario, x, id, tipo, () => new { tipo = "grado", x.Id, x.PersonaId, x.Titulo, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "certificaciones":
                {
                    if (Vacio(a.Nombre, 300)) return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (Vacio(a.EntidadEmisora, 300)) return Invalido("entidadEmisora", "La entidad emisora es obligatoria (m\u00e1ximo 300 caracteres).");
                    if (a.NumeroCertificado?.Length > 100) return Invalido("numeroCertificado", "M\u00e1ximo 100 caracteres.");
                    if (a.FechaEmision is { } e && a.FechaVencimiento is { } v && v < e)
                        return Invalido("fechaVencimiento", "La fecha de vencimiento no puede ser anterior a la de emisi\u00f3n.");
                    var x = new Certificacion
                    {
                        PersonaId = id, Nombre = a.Nombre!.Trim(), EntidadEmisora = a.EntidadEmisora!.Trim(),
                        NumeroCertificado = Limpio(a.NumeroCertificado), FechaEmision = a.FechaEmision, FechaVencimiento = a.FechaVencimiento,
                    };
                    return await Guardar(repo, inst, usuario, x, id, tipo, () => new { tipo = "certificacion", x.Id, x.PersonaId, x.Nombre, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "capacitaciones":
                {
                    if (Vacio(a.Nombre, 300)) return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (a.EntidadOrganizadora?.Length > 300) return Invalido("entidadOrganizadora", "M\u00e1ximo 300 caracteres.");
                    if (!Enum.TryParse<ModalidadCapacitacion>(a.Modalidad, true, out var mod) || !Enum.IsDefined(mod))
                        return Invalido("modalidad", "La modalidad no es v\u00e1lida (Aprovechamiento, Participacion, Asistencia, Impartida).");
                    if (a.Horas is not { } h || h <= 0 || h > 99999 || decimal.Round(h, 1) != h)
                        return Invalido("horas", "Las horas son obligatorias, mayores que cero y con un decimal como m\u00e1ximo.");
                    if (a.FechaInicio is not { } ini) return Invalido("fechaInicio", "La fecha de inicio es obligatoria.");
                    if (a.FechaFin is { } fin && fin < ini)
                        return Invalido("fechaFin", "La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio.");
                    var x = new Capacitacion
                    {
                        PersonaId = id, Nombre = a.Nombre!.Trim(), EntidadOrganizadora = Limpio(a.EntidadOrganizadora),
                        Modalidad = mod, Horas = h, FechaInicio = ini, FechaFin = a.FechaFin,
                    };
                    return await Guardar(repo, inst, usuario, x, id, tipo, () => new { tipo = "capacitacion", x.Id, x.PersonaId, x.Nombre, x.Horas, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "experiencias":
                {
                    if (Vacio(a.Empleador, 300)) return Invalido("empleador", "El empleador es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (Vacio(a.Puesto, 200)) return Invalido("puesto", "El puesto es obligatorio (m\u00e1ximo 200 caracteres).");
                    if (a.Descripcion?.Length > 2000) return Invalido("descripcion", "M\u00e1ximo 2000 caracteres.");
                    if (a.FechaInicio is not { } ini) return Invalido("fechaInicio", "La fecha de inicio es obligatoria.");
                    if (a.FechaFin is { } fin && fin < ini)
                        return Invalido("fechaFin", "La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio.");
                    var x = new ExperienciaLaboral
                    {
                        PersonaId = id, Empleador = a.Empleador!.Trim(), Puesto = a.Puesto!.Trim(), SectorPublico = a.SectorPublico ?? false,
                        FechaInicio = ini, FechaFin = a.FechaFin, Descripcion = Limpio(a.Descripcion),
                    };
                    return await Guardar(repo, inst, usuario, x, id, tipo, () => new { tipo = "experiencia", x.Id, x.PersonaId, x.Empleador, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "idiomas":
                {
                    if (Vacio(a.Nombre, 100)) return Invalido("nombre", "El idioma es obligatorio (m\u00e1ximo 100 caracteres).");
                    if (!Enum.TryParse<NivelMcer>(a.Nivel, true, out var nivel) || !Enum.IsDefined(nivel))
                        return Invalido("nivel", "El nivel no es v\u00e1lido (A1, A2, B1, B2, C1, C2).");
                    if (a.Constancia?.Length > 300) return Invalido("constancia", "M\u00e1ximo 300 caracteres.");
                    var x = new Idioma { PersonaId = id, Nombre = a.Nombre!.Trim(), Nivel = nivel, Constancia = Limpio(a.Constancia) };
                    return await Guardar(repo, inst, usuario, x, id, tipo, () => new { tipo = "idioma", x.Id, x.PersonaId, x.Nombre, nivel = x.Nivel.ToString(), estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                default:
                    return Results.NotFound();
            }
        });
    }

    private static async Task<IResult> Guardar<T>(IAtestadoRepositorio repo, long inst, IContextoUsuario usuario, T x, long personaId,
        string tipo, Func<object> dto, CancellationToken ct) where T : Atestado =>
        await repo.AgregarAsync(inst, usuario.UsuarioId, x, ct)
            ? Results.Created($"/personas/{personaId}/atestados/{tipo.ToLowerInvariant()}/{x.Id}", dto())
            : Results.NotFound();

    private static bool Vacio(string? s, int max) => string.IsNullOrWhiteSpace(s) || s.Trim().Length > max;

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static async Task<bool> Puede(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return false;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion);
    }

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
