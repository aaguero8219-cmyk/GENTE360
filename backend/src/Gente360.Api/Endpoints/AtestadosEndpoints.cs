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

    /// <summary>Union de campos de los cinco tipos; cada tipo toma los que le corresponden (otros, como estadoVerificacion, se ignoran).</summary>
    public sealed record AtestadoAlta(
        long? NivelAcademicoId, long? InstitucionEducativaId, long? PaisId, string? Carrera, string? Enfasis, string? Titulo,
        DateOnly? FechaObtencion, string? NumeroTituloRegistro, string? ReconocimientoEquiparacion, string? IncorporacionColegio,
        string? Nombre, string? EntidadEmisora, string? NumeroCertificado, DateOnly? FechaEmision, DateOnly? FechaVencimiento,
        string? EnlaceVerificacionEmisor, string? EntidadOrganizadora, string? Modalidad, decimal? Horas, DateOnly? FechaInicio,
        DateOnly? FechaFin, string? AreaTematica, bool? FinanciamientoInstitucional, string? Certificado,
        string? Empleador, string? Puesto, string? Tipo, bool? Interna, bool? SectorPublico, string? Descripcion, string? Constancia,
        string? Nivel, string? Colegio, string? NumeroCarne, string? EstadoColegiatura, DateOnly? FechaVencimientoColegiatura);

    public static void MapAtestados(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/atestados").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAtestadoRepositorio repo, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, ctx.InstitucionId!.Value, persona, ct)) return Results.NotFound();
            var a = await repo.ListarAsync(ctx.InstitucionId!.Value, id, ct);
            return Results.Ok(new
            {
                grados = a.Grados.Select(x => new { tipo = "grado", x.Id, x.PersonaId, x.NivelAcademicoId, x.InstitucionEducativaId, x.PaisId, x.Carrera, x.Enfasis, x.Titulo, x.FechaObtencion, x.NumeroTituloRegistro, x.ReconocimientoEquiparacion, x.IncorporacionColegio, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
                certificaciones = a.Certificaciones.Select(x => new { tipo = "certificacion", x.Id, x.PersonaId, x.Nombre, x.EntidadEmisora, x.NumeroCertificado, x.FechaEmision, x.FechaVencimiento, x.EnlaceVerificacionEmisor, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
                capacitaciones = a.Capacitaciones.Select(x => new { tipo = "capacitacion", x.Id, x.PersonaId, x.Nombre, x.EntidadOrganizadora, modalidad = x.Modalidad.ToString(), x.Horas, x.FechaInicio, x.FechaFin, x.AreaTematica, x.FinanciamientoInstitucional, x.Certificado, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
                experiencias = a.Experiencias.Select(x => new { tipo = "experiencia", x.Id, x.PersonaId, x.Empleador, x.Interna, x.SectorPublico, x.Puesto, tipoExperiencia = x.Tipo.ToString(), x.FechaInicio, x.FechaFin, x.Descripcion, x.Constancia, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
                idiomas = a.Idiomas.Select(x => new { tipo = "idioma", x.Id, x.PersonaId, x.Nombre, nivel = x.Nivel.ToString(), x.Constancia, x.Colegio, x.NumeroCarne, x.EstadoColegiatura, x.FechaVencimientoColegiatura, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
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
                    if (a.NivelAcademicoId is null) return Invalido("nivelAcademicoId", "El nivel acad\u00e9mico es obligatorio.");
                    if (a.InstitucionEducativaId is null) return Invalido("institucionEducativaId", "La instituci\u00f3n educativa es obligatoria.");
                    if (FueraDeRango(a.Carrera, 300)) return Invalido("carrera", "La carrera es obligatoria (m\u00e1ximo 300 caracteres).");
                    if (FueraDeRango(a.Titulo, 300)) return Invalido("titulo", "El t\u00edtulo es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (a.FechaObtencion is null) return Invalido("fechaObtencion", "La fecha de obtenci\u00f3n es obligatoria.");
                    if (FueraDeRango(a.NumeroTituloRegistro, 100)) return Invalido("numeroTituloRegistro", "El n\u00famero de t\u00edtulo o registro es obligatorio (m\u00e1ximo 100 caracteres).");
                    if (a.Enfasis?.Length > 300) return Invalido("enfasis", "M\u00e1ximo 300 caracteres.");
                    if (a.ReconocimientoEquiparacion?.Length > 300) return Invalido("reconocimientoEquiparacion", "M\u00e1ximo 300 caracteres.");
                    if (a.IncorporacionColegio?.Length > 300) return Invalido("incorporacionColegio", "M\u00e1ximo 300 caracteres.");
                    var x = new GradoAcademico
                    {
                        PersonaId = id, NivelAcademicoId = a.NivelAcademicoId.Value, InstitucionEducativaId = a.InstitucionEducativaId.Value,
                        PaisId = a.PaisId, Carrera = a.Carrera!.Trim(), Enfasis = Limpio(a.Enfasis), Titulo = a.Titulo!.Trim(),
                        FechaObtencion = a.FechaObtencion.Value, NumeroTituloRegistro = a.NumeroTituloRegistro!.Trim(),
                        ReconocimientoEquiparacion = Limpio(a.ReconocimientoEquiparacion), IncorporacionColegio = Limpio(a.IncorporacionColegio),
                    };
                    return await Guardar(repo, inst, usuario, x, () => new { tipo = "grado", x.Id, x.PersonaId, x.Carrera, x.Titulo, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "certificaciones":
                {
                    if (FueraDeRango(a.Nombre, 300)) return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (FueraDeRango(a.EntidadEmisora, 300)) return Invalido("entidadEmisora", "La entidad emisora es obligatoria (m\u00e1ximo 300 caracteres).");
                    if (a.EnlaceVerificacionEmisor?.Length > 500) return Invalido("enlaceVerificacionEmisor", "M\u00e1ximo 500 caracteres.");
                    if (a.NumeroCertificado?.Length > 100) return Invalido("numeroCertificado", "M\u00e1ximo 100 caracteres.");
                    if (a.FechaEmision is { } e && a.FechaVencimiento is { } v && v < e)
                        return Invalido("fechaVencimiento", "La fecha de vencimiento no puede ser anterior a la de emisi\u00f3n.");
                    var x = new Certificacion
                    {
                        PersonaId = id, Nombre = a.Nombre!.Trim(), EntidadEmisora = a.EntidadEmisora!.Trim(),
                        NumeroCertificado = Limpio(a.NumeroCertificado), EnlaceVerificacionEmisor = Limpio(a.EnlaceVerificacionEmisor), FechaEmision = a.FechaEmision, FechaVencimiento = a.FechaVencimiento,
                    };
                    return await Guardar(repo, inst, usuario, x, () => new { tipo = "certificacion", x.Id, x.PersonaId, x.Nombre, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "capacitaciones":
                {
                    if (FueraDeRango(a.Nombre, 300)) return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (a.EntidadOrganizadora?.Length > 300) return Invalido("entidadOrganizadora", "M\u00e1ximo 300 caracteres.");
                    if (a.AreaTematica?.Length > 200) return Invalido("areaTematica", "M\u00e1ximo 200 caracteres.");
                    if (a.Certificado?.Length > 300) return Invalido("certificado", "M\u00e1ximo 300 caracteres.");
                    if (!TryEnum<ModalidadCapacitacion>(a.Modalidad, out var mod))
                        return Invalido("modalidad", "La modalidad no es v\u00e1lida (Aprovechamiento, Participacion, Asistencia, Impartido).");
                    if (a.Horas is not { } h || h <= 0 || h > 99999 || decimal.Round(h, 1) != h)
                        return Invalido("horas", "Las horas son obligatorias, mayores que cero y con un decimal como m\u00e1ximo.");
                    if (a.FechaInicio is not { } ini) return Invalido("fechaInicio", "La fecha de inicio es obligatoria.");
                    if (a.FechaFin is { } fin && fin < ini)
                        return Invalido("fechaFin", "La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio.");
                    var x = new Capacitacion
                    {
                        PersonaId = id, Nombre = a.Nombre!.Trim(), EntidadOrganizadora = Limpio(a.EntidadOrganizadora),
                        Modalidad = mod, Horas = h, FechaInicio = ini, FechaFin = a.FechaFin, AreaTematica = Limpio(a.AreaTematica),
                        FinanciamientoInstitucional = a.FinanciamientoInstitucional ?? false, Certificado = Limpio(a.Certificado),
                    };
                    return await Guardar(repo, inst, usuario, x, () => new { tipo = "capacitacion", x.Id, x.PersonaId, x.Nombre, x.Horas, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "experiencias":
                {
                    if (FueraDeRango(a.Empleador, 300)) return Invalido("empleador", "El empleador es obligatorio (m\u00e1ximo 300 caracteres).");
                    if (FueraDeRango(a.Puesto, 200)) return Invalido("puesto", "El puesto es obligatorio (m\u00e1ximo 200 caracteres).");
                    if (!TryEnum<TipoExperiencia>(a.Tipo, out var tipoExp)) return Invalido("tipo", "El tipo no es v\u00e1lido (Profesional, Tecnica, Docente, Jefatura).");
                    if (a.Constancia?.Length > 300) return Invalido("constancia", "M\u00e1ximo 300 caracteres.");
                    if (a.Descripcion?.Length > 2000) return Invalido("descripcion", "M\u00e1ximo 2000 caracteres.");
                    if (a.FechaInicio is not { } ini) return Invalido("fechaInicio", "La fecha de inicio es obligatoria.");
                    if (a.FechaFin is { } fin && fin < ini)
                        return Invalido("fechaFin", "La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio.");
                    var x = new ExperienciaLaboral
                    {
                        PersonaId = id, Empleador = a.Empleador!.Trim(), Puesto = a.Puesto!.Trim(), SectorPublico = a.SectorPublico ?? false, Interna = a.Interna ?? false, Tipo = tipoExp, Constancia = Limpio(a.Constancia),
                        FechaInicio = ini, FechaFin = a.FechaFin, Descripcion = Limpio(a.Descripcion),
                    };
                    return await Guardar(repo, inst, usuario, x, () => new { tipo = "experiencia", x.Id, x.PersonaId, x.Empleador, estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                case "idiomas":
                {
                    if (FueraDeRango(a.Nombre, 100)) return Invalido("nombre", "El idioma es obligatorio (m\u00e1ximo 100 caracteres).");
                    if (!TryEnum<NivelMcer>(a.Nivel, out var nivel))
                        return Invalido("nivel", "El nivel no es v\u00e1lido (A1, A2, B1, B2, C1, C2).");
                    if (a.Constancia?.Length > 300) return Invalido("constancia", "M\u00e1ximo 300 caracteres.");
                    if (a.Colegio?.Length > 200) return Invalido("colegio", "M\u00e1ximo 200 caracteres.");
                    if (a.NumeroCarne?.Length > 100) return Invalido("numeroCarne", "M\u00e1ximo 100 caracteres.");
                    if (a.EstadoColegiatura?.Length > 50) return Invalido("estadoColegiatura", "M\u00e1ximo 50 caracteres.");
                    var x = new Idioma
                    {
                        PersonaId = id, Nombre = a.Nombre!.Trim(), Nivel = nivel, Constancia = Limpio(a.Constancia), Colegio = Limpio(a.Colegio),
                        NumeroCarne = Limpio(a.NumeroCarne), EstadoColegiatura = Limpio(a.EstadoColegiatura),
                        FechaVencimientoColegiatura = a.FechaVencimientoColegiatura,
                    };
                    return await Guardar(repo, inst, usuario, x, () => new { tipo = "idioma", x.Id, x.PersonaId, x.Nombre, nivel = x.Nivel.ToString(), estadoVerificacion = x.EstadoVerificacion.ToString() }, ct);
                }
                default:
                    return Results.NotFound();
            }
        });

        g.MapPost("/{tipo}/{aid:long}/tomar", (long id, string tipo, long aid, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_tomado", conSeparacion: false, null, http, ctx, repo, personas, usuario, ct,
                (a, actor, _) => { a.EstadoVerificacion = EstadoVerificacion.EnRevision; a.EnRevisionPor = actor.Id; }));

        g.MapPost("/{tipo}/{aid:long}/verificar", (long id, string tipo, long aid, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_verificado", conSeparacion: true, null, http, ctx, repo, personas, usuario, ct,
                (a, actor, _) =>
                {
                    a.EstadoVerificacion = EstadoVerificacion.Verificado; a.VerificadoPor = actor.Id;
                    a.FechaVerificacion = DateTimeOffset.UtcNow; a.EnRevisionPor = null;
                }));

        g.MapPost("/{tipo}/{aid:long}/rechazar", (long id, string tipo, long aid, MotivoRevision? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_rechazado", conSeparacion: true, cuerpo?.Motivo, http, ctx, repo, personas, usuario, ct,
                (a, _, motivo) => { a.EstadoVerificacion = EstadoVerificacion.Rechazado; a.Observacion = motivo; a.EnRevisionPor = null; },
                motivoObligatorio: true));

        g.MapPost("/{tipo}/{aid:long}/subsanacion", (long id, string tipo, long aid, MotivoRevision? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_subsanacion", conSeparacion: true, cuerpo?.Motivo, http, ctx, repo, personas, usuario, ct,
                (a, _, motivo) => { a.EstadoVerificacion = EstadoVerificacion.RequiereSubsanacion; a.Observacion = motivo; a.EnRevisionPor = null; },
                motivoObligatorio: true));
    }

    public sealed record MotivoRevision(string? Motivo);

    // NOTA de concurrencia: la validacion del estado y el guardado NO son atomicos; dos revisores actuando a la vez sobre el
    // mismo atestado podrian pasar ambos la verificacion y gana la ultima escritura. Brecha aceptada en este incremento
    // (el bloqueo suave de tomar muestra quien lo tiene); un endurecimiento futuro puede usar SELECT ... FOR UPDATE o un token de concurrencia.
    private static async Task<IResult> Transicion(long id, string tipo, long aid, string accion, bool conSeparacion, string? motivo,
        HttpContext http, ContextoInstitucionPeticion ctx, IAtestadoRepositorio repo, IPersonaRepositorio personas,
        IContextoUsuario usuario, CancellationToken ct, Action<Atestado, Usuario, string?> mutar, bool motivoObligatorio = false)
    {
        if (await ActorVerificador(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (await repo.ObtenerAsync(inst, tipo, aid, ct) is not { } atestado || atestado.PersonaId != id) return Results.NotFound();
        if (await personas.ObtenerAsync(inst, atestado.PersonaId, ct) is not { } persona
            || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
        if (conSeparacion && atestado.CreadoPor == actor.Id)
            return Results.Conflict(new { error = "Separacion de deberes: quien registro el atestado no puede revisarlo." });
        if (atestado.EstadoVerificacion is not (EstadoVerificacion.Pendiente or EstadoVerificacion.EnRevision))
            return Results.Conflict(new { error = $"Transicion no permitida desde el estado {atestado.EstadoVerificacion}." });
        string? m = null;
        if (motivoObligatorio)
        {
            m = motivo?.Trim();
            if (string.IsNullOrEmpty(m) || m.Length > 1000) return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
        }
        mutar(atestado, actor, m);
        await repo.ActualizarAsync(atestado, accion, usuario.UsuarioId,
            $"{{\"personaId\":{atestado.PersonaId},\"estado\":\"{atestado.EstadoVerificacion}\"}}", ct);
        return Results.Ok(new { atestado.Id, atestado.PersonaId, estadoVerificacion = atestado.EstadoVerificacion.ToString(), observacion = atestado.Observacion });
    }

    private static async Task<Usuario?> ActorVerificador(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "atestados", "verificar") ? actor : null;
    }

    private static async Task<IResult> Guardar<T>(IAtestadoRepositorio repo, long inst, IContextoUsuario usuario, T x,
        Func<object> dto, CancellationToken ct) where T : Atestado =>
        await repo.AgregarAsync(inst, usuario.UsuarioId, x, ct) switch
        {
            ResultadoAtestado.Creado => Results.Json(dto(), statusCode: StatusCodes.Status201Created),
            ResultadoAtestado.CatalogoInvalido => Invalido("catalogo", "El nivel acad\u00e9mico, la instituci\u00f3n educativa o el pa\u00eds no existen en el cat\u00e1logo."),
            _ => Results.NotFound(),
        };

    /// <summary>Solo nombres definidos: rechaza numericos ("1") y valores fuera del enum.</summary>
    private static bool TryEnum<TEnum>(string? valor, out TEnum resultado) where TEnum : struct, Enum
    {
        resultado = default;
        return !string.IsNullOrWhiteSpace(valor) && !char.IsDigit(valor.Trim()[0]) && valor.Trim()[0] != '-'
            && Enum.TryParse(valor.Trim(), true, out resultado) && Enum.IsDefined(resultado);
    }

    private static bool FueraDeRango(string? s, int max) => string.IsNullOrWhiteSpace(s) || s.Trim().Length > max;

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
