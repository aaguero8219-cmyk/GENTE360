using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Atestados de la persona (grados, certificaciones, capacitaciones, experiencia, idiomas). Nacen Pendiente.
/// Lectura = personas.ver; alta = personas.editar; verificacion (tomar/verificar/rechazar/subsanacion + bandeja) = atestados.verificar;
/// edicion de subsanacion y reenviar = expediente.editar. Las transiciones estan acotadas por poblacion y con separacion de deberes.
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
        DateOnly? FechaFin, string? AreaTematica, string? Financiamiento, string? Certificado,
        string? Empleador, string? Puesto, string? Tipo, bool? Interna, bool? SectorPublico, string? Descripcion, string? Constancia,
        string? Nivel, string? Colegio, string? NumeroCarne, string? EstadoColegiatura, DateOnly? FechaVencimientoColegiatura,
        DateOnly? FechaReconocimiento = null, string? OrigenLicenciatura = null);

    public static void MapAtestados(this IEndpointRouteBuilder app)
    {
        app.MapGet("/atestados/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            if (await ActorVerificador(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var (items, total) = await repo.BandejaAsync(inst, visible, Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            return Results.Ok(new { items, total });
        }).RequireAuthorization();

        var g = app.MapGroup("/personas/{id:long}/atestados").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAtestadoRepositorio repo, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, ctx.InstitucionId!.Value, persona, ct)) return Results.NotFound();
            var a = await repo.ListarAsync(ctx.InstitucionId!.Value, id, ct);
            return Results.Ok(Listado(a));
        });

        g.MapPost("/{tipo}", async (long id, string tipo, AtestadoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var (x, error, dto) = Construir(tipo, id, a);
            if (error is not null) return error;
            return await Guardar(repo, inst, usuario, x!, dto!, ct);
        });

        g.MapPost("/{tipo}/{aid:long}/tomar", (long id, string tipo, long aid, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_tomado", conSeparacion: false, null, http, ctx, repo, personas, usuario, ct,
                (a, actor, _) => { a.EstadoVerificacion = EstadoVerificacion.EnRevision; a.EnRevisionPor = actor.Id; }));

        g.MapPost("/{tipo}/{aid:long}/verificar", (long id, string tipo, long aid, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, IVerificadorStepUp stepUp, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_verificado", conSeparacion: true, null, http, ctx, repo, personas, usuario, ct,
                (a, actor, _) =>
                {
                    a.EstadoVerificacion = EstadoVerificacion.Verificado; a.VerificadoPor = actor.Id;
                    a.FechaVerificacion = DateTimeOffset.UtcNow; a.EnRevisionPor = null;
                }, stepUp: stepUp));

        g.MapPost("/{tipo}/{aid:long}/rechazar", (long id, string tipo, long aid, MotivoRevision? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_rechazado", conSeparacion: true, cuerpo?.Motivo, http, ctx, repo, personas, usuario, ct,
                (a, _, motivo) => { a.EstadoVerificacion = EstadoVerificacion.Rechazado; a.Observacion = motivo; a.EnRevisionPor = null; },
                motivoObligatorio: true));

        g.MapPost("/{tipo}/{aid:long}/subsanacion", (long id, string tipo, long aid, MotivoRevision? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
            Transicion(id, tipo, aid, "atestado_subsanacion", conSeparacion: true, cuerpo?.Motivo, http, ctx, repo, personas, usuario, ct,
                (a, _, motivo) =>
                {
                    a.EstadoVerificacion = EstadoVerificacion.RequiereSubsanacion; a.Observacion = motivo; a.EnRevisionPor = null;
                    a.VerificadoPor = null; a.FechaVerificacion = null;
                },
                motivoObligatorio: true, verificadoEnSolicitudDevuelta: true));

        g.MapPut("/{tipo}/{aid:long}", async (long id, string tipo, long aid, AtestadoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (await ActorEditor(http, ctx, ct) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, tipo, aid, ct) is not { } atestado || atestado.PersonaId != id) return Results.NotFound();
            if (await personas.ObtenerAsync(inst, atestado.PersonaId, ct) is not { } persona
                || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
            if (atestado.EstadoVerificacion is not (EstadoVerificacion.RequiereSubsanacion or EstadoVerificacion.Verificado))
                return Results.Conflict(new { error = $"Solo se puede editar un atestado en subsanaci\u00f3n o verificado (estado actual: {atestado.EstadoVerificacion})." });
            var (nuevo, error, _) = Construir(tipo, id, a);
            if (error is not null) return error;
            if (!await repo.CatalogoValidoAsync(nuevo!, ct))
                return Invalido("catalogo", "El nivel acad\u00e9mico, la instituci\u00f3n educativa o el pa\u00eds no existen en el cat\u00e1logo.");
            Aplicar(atestado, nuevo!);
            if (atestado.EstadoVerificacion == EstadoVerificacion.Verificado)
            {
                atestado.EstadoVerificacion = EstadoVerificacion.Pendiente; atestado.VerificadoPor = null; atestado.FechaVerificacion = null;
            }
            await repo.ActualizarAsync(atestado, "atestado_editado", usuario.UsuarioId,
                $"{{\"personaId\":{atestado.PersonaId},\"estado\":\"{atestado.EstadoVerificacion}\"}}", ct);
            return Results.NoContent();
        });

        g.MapPost("/{tipo}/{aid:long}/reenviar", async (long id, string tipo, long aid, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (await ActorEditor(http, ctx, ct) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, tipo, aid, ct) is not { } atestado || atestado.PersonaId != id) return Results.NotFound();
            if (await personas.ObtenerAsync(inst, atestado.PersonaId, ct) is not { } persona
                || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
            if (atestado.EstadoVerificacion != EstadoVerificacion.RequiereSubsanacion)
                return Results.Conflict(new { error = $"Solo se puede reenviar un atestado en subsanaci\u00f3n (estado actual: {atestado.EstadoVerificacion})." });
            atestado.EstadoVerificacion = EstadoVerificacion.Pendiente; atestado.Observacion = null; atestado.EnRevisionPor = null;
            await repo.ActualizarAsync(atestado, "atestado_reenviado", usuario.UsuarioId,
                $"{{\"personaId\":{atestado.PersonaId},\"estado\":\"Pendiente\"}}", ct);
            return Results.NoContent();
        });
    }

    /// <summary>Forma comun del listado de atestados de una persona (RH y autoservicio).</summary>
    internal static object Listado(AtestadosPersona a) => new
    {
        grados = a.Grados.Select(x => new { tipo = "grado", x.Id, x.PersonaId, x.NivelAcademicoId, x.InstitucionEducativaId, x.PaisId, x.Carrera, x.Enfasis, x.Titulo, x.FechaObtencion, x.NumeroTituloRegistro, x.ReconocimientoEquiparacion, x.IncorporacionColegio, x.FechaReconocimiento, origenLicenciatura = x.OrigenLicenciatura?.ToString(), estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
        certificaciones = a.Certificaciones.Select(x => new { tipo = "certificacion", x.Id, x.PersonaId, x.Nombre, x.EntidadEmisora, x.NumeroCertificado, x.FechaEmision, x.FechaVencimiento, x.EnlaceVerificacionEmisor, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
        capacitaciones = a.Capacitaciones.Select(x => new { tipo = "capacitacion", x.Id, x.PersonaId, x.Nombre, x.EntidadOrganizadora, modalidad = x.Modalidad.ToString(), x.Horas, x.FechaInicio, x.FechaFin, x.AreaTematica, financiamiento = x.Financiamiento.ToString(), x.Certificado, x.FechaReconocimiento, x.FechaVencimiento, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
        experiencias = a.Experiencias.Select(x => new { tipo = "experiencia", x.Id, x.PersonaId, x.Empleador, x.Interna, x.SectorPublico, x.Puesto, tipoExperiencia = x.Tipo.ToString(), x.FechaInicio, x.FechaFin, x.Descripcion, x.Constancia, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
        idiomas = a.Idiomas.Select(x => new { tipo = "idioma", x.Id, x.PersonaId, x.Nombre, nivel = x.Nivel.ToString(), x.Constancia, x.Colegio, x.NumeroCarne, x.EstadoColegiatura, x.FechaVencimientoColegiatura, estadoVerificacion = x.EstadoVerificacion.ToString(), creadoPor = x.CreadoPor, enRevisionPor = x.EnRevisionPor, verificadoPor = x.VerificadoPor, fechaVerificacion = x.FechaVerificacion, observacion = x.Observacion }),
    };

    /// <summary>Valida los campos del tipo y arma la entidad (compartido por alta y edicion).</summary>
    internal static (Atestado? Entidad, IResult? Error, Func<object>? Dto) Construir(string tipo, long id, AtestadoAlta a)
    {
        switch (tipo.ToLowerInvariant())
        {
            case "grados":
            {
                if (a.NivelAcademicoId is null) return (null, Invalido("nivelAcademicoId", "El nivel acad\u00e9mico es obligatorio."), null);
                if (a.InstitucionEducativaId is null) return (null, Invalido("institucionEducativaId", "La instituci\u00f3n educativa es obligatoria."), null);
                if (FueraDeRango(a.Carrera, 300)) return (null, Invalido("carrera", "La carrera es obligatoria (m\u00e1ximo 300 caracteres)."), null);
                if (FueraDeRango(a.Titulo, 300)) return (null, Invalido("titulo", "El t\u00edtulo es obligatorio (m\u00e1ximo 300 caracteres)."), null);
                if (a.FechaObtencion is null) return (null, Invalido("fechaObtencion", "La fecha de obtenci\u00f3n es obligatoria."), null);
                if (FueraDeRango(a.NumeroTituloRegistro, 100)) return (null, Invalido("numeroTituloRegistro", "El n\u00famero de t\u00edtulo o registro es obligatorio (m\u00e1ximo 100 caracteres)."), null);
                if (a.Enfasis?.Length > 300) return (null, Invalido("enfasis", "M\u00e1ximo 300 caracteres."), null);
                if (a.ReconocimientoEquiparacion?.Length > 300) return (null, Invalido("reconocimientoEquiparacion", "M\u00e1ximo 300 caracteres."), null);
                if (a.IncorporacionColegio?.Length > 300) return (null, Invalido("incorporacionColegio", "M\u00e1ximo 300 caracteres."), null);
                OrigenLicenciatura? origen = null;
                if (!string.IsNullOrWhiteSpace(a.OrigenLicenciatura))
                {
                    if (!TryEnum<OrigenLicenciatura>(a.OrigenLicenciatura, out var og))
                        return (null, Invalido("origenLicenciatura", "El origen de la licenciatura no es v\u00e1lido (DerivaDelBachillerato, Independiente)."), null);
                    origen = og;
                }
                var x = new GradoAcademico
                {
                    PersonaId = id, NivelAcademicoId = a.NivelAcademicoId.Value, InstitucionEducativaId = a.InstitucionEducativaId.Value,
                    PaisId = a.PaisId, Carrera = a.Carrera!.Trim(), Enfasis = Limpio(a.Enfasis), Titulo = a.Titulo!.Trim(),
                    FechaObtencion = a.FechaObtencion.Value, NumeroTituloRegistro = a.NumeroTituloRegistro!.Trim(),
                    ReconocimientoEquiparacion = Limpio(a.ReconocimientoEquiparacion), IncorporacionColegio = Limpio(a.IncorporacionColegio), FechaReconocimiento = a.FechaReconocimiento, OrigenLicenciatura = origen,
                };
                return (x, null, () => new { tipo = "grado", x.Id, x.PersonaId, x.Carrera, x.Titulo, estadoVerificacion = x.EstadoVerificacion.ToString() });
            }
            case "certificaciones":
            {
                if (FueraDeRango(a.Nombre, 300)) return (null, Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 300 caracteres)."), null);
                if (FueraDeRango(a.EntidadEmisora, 300)) return (null, Invalido("entidadEmisora", "La entidad emisora es obligatoria (m\u00e1ximo 300 caracteres)."), null);
                if (a.EnlaceVerificacionEmisor?.Length > 500) return (null, Invalido("enlaceVerificacionEmisor", "M\u00e1ximo 500 caracteres."), null);
                if (a.NumeroCertificado?.Length > 100) return (null, Invalido("numeroCertificado", "M\u00e1ximo 100 caracteres."), null);
                if (a.FechaEmision is { } e && a.FechaVencimiento is { } v && v < e)
                    return (null, Invalido("fechaVencimiento", "La fecha de vencimiento no puede ser anterior a la de emisi\u00f3n."), null);
                var x = new Certificacion
                {
                    PersonaId = id, Nombre = a.Nombre!.Trim(), EntidadEmisora = a.EntidadEmisora!.Trim(),
                    NumeroCertificado = Limpio(a.NumeroCertificado), EnlaceVerificacionEmisor = Limpio(a.EnlaceVerificacionEmisor), FechaEmision = a.FechaEmision, FechaVencimiento = a.FechaVencimiento,
                };
                return (x, null, () => new { tipo = "certificacion", x.Id, x.PersonaId, x.Nombre, estadoVerificacion = x.EstadoVerificacion.ToString() });
            }
            case "capacitaciones":
            {
                if (FueraDeRango(a.Nombre, 300)) return (null, Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 300 caracteres)."), null);
                if (a.EntidadOrganizadora?.Length > 300) return (null, Invalido("entidadOrganizadora", "M\u00e1ximo 300 caracteres."), null);
                if (a.AreaTematica?.Length > 200) return (null, Invalido("areaTematica", "M\u00e1ximo 200 caracteres."), null);
                if (a.Certificado?.Length > 300) return (null, Invalido("certificado", "M\u00e1ximo 300 caracteres."), null);
                if (!TryEnum<ModalidadCapacitacion>(a.Modalidad, out var mod))
                    return (null, Invalido("modalidad", "La modalidad no es v\u00e1lida (Aprovechamiento, Participacion, Asistencia, Impartido)."), null);
                if (a.Horas is not { } h || h <= 0 || h > 99999 || decimal.Round(h, 1) != h)
                    return (null, Invalido("horas", "Las horas son obligatorias, mayores que cero y con un decimal como m\u00e1ximo."), null);
                if (a.FechaInicio is not { } ini) return (null, Invalido("fechaInicio", "La fecha de inicio es obligatoria."), null);
                if (a.FechaFin is { } fin && fin < ini)
                    return (null, Invalido("fechaFin", "La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio."), null);
                if (a.FechaVencimiento is { } vcto && vcto < ini)
                    return (null, Invalido("fechaVencimiento", "La fecha de vencimiento no puede ser anterior a la fecha de inicio."), null);
                if (a.FechaReconocimiento is { } rec && a.FechaVencimiento is { } vc2 && vc2 < rec)
                    return (null, Invalido("fechaVencimiento", "La fecha de vencimiento no puede ser anterior a la de reconocimiento."), null);
                var fin0 = Gente360.Dominio.Carrera.OrigenFinanciamiento.SinDeclarar;
                if (!string.IsNullOrWhiteSpace(a.Financiamiento)
                    && !TryEnum<Gente360.Dominio.Carrera.OrigenFinanciamiento>(a.Financiamiento, out fin0))
                    return (null, Invalido("financiamiento", "El origen del financiamiento no es v\u00e1lido (SinDeclarar, Propio, InstitucionPublica, ActividadGratuita)."), null);
                var x = new Capacitacion
                {
                    PersonaId = id, Nombre = a.Nombre!.Trim(), EntidadOrganizadora = Limpio(a.EntidadOrganizadora),
                    Modalidad = mod, Horas = h, FechaInicio = ini, FechaFin = a.FechaFin, AreaTematica = Limpio(a.AreaTematica),
                    Financiamiento = fin0, Certificado = Limpio(a.Certificado), FechaReconocimiento = a.FechaReconocimiento, FechaVencimiento = a.FechaVencimiento,
                };
                return (x, null, () => new { tipo = "capacitacion", x.Id, x.PersonaId, x.Nombre, x.Horas, estadoVerificacion = x.EstadoVerificacion.ToString() });
            }
            case "experiencias":
            {
                if (FueraDeRango(a.Empleador, 300)) return (null, Invalido("empleador", "El empleador es obligatorio (m\u00e1ximo 300 caracteres)."), null);
                if (FueraDeRango(a.Puesto, 200)) return (null, Invalido("puesto", "El puesto es obligatorio (m\u00e1ximo 200 caracteres)."), null);
                if (!TryEnum<TipoExperiencia>(a.Tipo, out var tipoExp)) return (null, Invalido("tipo", "El tipo no es v\u00e1lido (Profesional, Tecnica, Docente, Jefatura)."), null);
                if (a.Constancia?.Length > 300) return (null, Invalido("constancia", "M\u00e1ximo 300 caracteres."), null);
                if (a.Descripcion?.Length > 2000) return (null, Invalido("descripcion", "M\u00e1ximo 2000 caracteres."), null);
                if (a.FechaInicio is not { } ini) return (null, Invalido("fechaInicio", "La fecha de inicio es obligatoria."), null);
                if (a.FechaFin is { } fin && fin < ini)
                    return (null, Invalido("fechaFin", "La fecha de finalizaci\u00f3n no puede ser anterior a la fecha de inicio."), null);
                var x = new ExperienciaLaboral
                {
                    PersonaId = id, Empleador = a.Empleador!.Trim(), Puesto = a.Puesto!.Trim(), SectorPublico = a.SectorPublico ?? false, Interna = a.Interna ?? false, Tipo = tipoExp, Constancia = Limpio(a.Constancia),
                    FechaInicio = ini, FechaFin = a.FechaFin, Descripcion = Limpio(a.Descripcion),
                };
                return (x, null, () => new { tipo = "experiencia", x.Id, x.PersonaId, x.Empleador, estadoVerificacion = x.EstadoVerificacion.ToString() });
            }
            case "idiomas":
            {
                if (FueraDeRango(a.Nombre, 100)) return (null, Invalido("nombre", "El idioma es obligatorio (m\u00e1ximo 100 caracteres)."), null);
                if (!TryEnum<NivelMcer>(a.Nivel, out var nivel))
                    return (null, Invalido("nivel", "El nivel no es v\u00e1lido (A1, A2, B1, B2, C1, C2)."), null);
                if (a.Constancia?.Length > 300) return (null, Invalido("constancia", "M\u00e1ximo 300 caracteres."), null);
                if (a.Colegio?.Length > 200) return (null, Invalido("colegio", "M\u00e1ximo 200 caracteres."), null);
                if (a.NumeroCarne?.Length > 100) return (null, Invalido("numeroCarne", "M\u00e1ximo 100 caracteres."), null);
                if (a.EstadoColegiatura?.Length > 50) return (null, Invalido("estadoColegiatura", "M\u00e1ximo 50 caracteres."), null);
                var x = new Idioma
                {
                    PersonaId = id, Nombre = a.Nombre!.Trim(), Nivel = nivel, Constancia = Limpio(a.Constancia), Colegio = Limpio(a.Colegio),
                    NumeroCarne = Limpio(a.NumeroCarne), EstadoColegiatura = Limpio(a.EstadoColegiatura),
                    FechaVencimientoColegiatura = a.FechaVencimientoColegiatura,
                };
                return (x, null, () => new { tipo = "idioma", x.Id, x.PersonaId, x.Nombre, nivel = x.Nivel.ToString(), estadoVerificacion = x.EstadoVerificacion.ToString() });
            }
            default:
                return (null, Results.NotFound(), null);
        }
    }

    public sealed record MotivoRevision(string? Motivo);

    // NOTA de concurrencia: la validacion del estado y el guardado NO son atomicos; dos revisores actuando a la vez sobre el
    // mismo atestado podrian pasar ambos la verificacion y gana la ultima escritura. Brecha aceptada en este incremento
    // (el bloqueo suave de tomar muestra quien lo tiene); un endurecimiento futuro puede usar SELECT ... FOR UPDATE o un token de concurrencia.
    private static async Task<IResult> Transicion(long id, string tipo, long aid, string accion, bool conSeparacion, string? motivo,
        HttpContext http, ContextoInstitucionPeticion ctx, IAtestadoRepositorio repo, IPersonaRepositorio personas,
        IContextoUsuario usuario, CancellationToken ct, Action<Atestado, Usuario, string?> mutar, bool motivoObligatorio = false, IVerificadorStepUp? stepUp = null, bool verificadoEnSolicitudDevuelta = false)
    {
        if (await ActorVerificador(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (await repo.ObtenerAsync(inst, tipo, aid, ct) is not { } atestado || atestado.PersonaId != id) return Results.NotFound();
        if (await personas.ObtenerAsync(inst, atestado.PersonaId, ct) is not { } persona
            || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
        if (conSeparacion && atestado.CreadoPor == actor.Id)
            return Results.Conflict(new { error = "Separacion de deberes: quien registro el atestado no puede revisarlo." });
        // Un verificado solo se reabre si su solicitud de carrera fue devuelta: es la via para que la persona corrija y reenvie (Inc 27.1).
        var reabrible = verificadoEnSolicitudDevuelta && atestado.EstadoVerificacion == EstadoVerificacion.Verificado
            && await EnSolicitudDevueltaAsync(http, inst, atestado, ct);
        if (!reabrible && atestado.EstadoVerificacion is not (EstadoVerificacion.Pendiente or EstadoVerificacion.EnRevision))
            return Results.Conflict(new { error = $"Transicion no permitida desde el estado {atestado.EstadoVerificacion}." });
        if (stepUp is not null && await stepUp.VerificarAsync(http, actor, inst, "atestado", aid, ct) is { } errStepUp) return errStepUp;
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

    private static async Task<bool> EnSolicitudDevueltaAsync(HttpContext http, long inst, Atestado atestado, CancellationToken ct)
    {
        var tipo = atestado switch { GradoAcademico => "GradoAcademico", Capacitacion => "Capacitacion", _ => null };
        if (tipo is null) return false;
        var db = http.RequestServices.GetRequiredService<Gente360DbContext>();
        return await (from a in db.SolicitudesCarreraAtestados.AsNoTracking()
                      join s in db.Solicitudes.AsNoTracking() on a.SolicitudId equals s.Id
                      where a.InstitucionId == inst && s.InstitucionId == inst && a.AtestadoTipo == tipo && a.AtestadoId == atestado.Id
                            && s.Estado == Gente360.Dominio.Carrera.EstadoSolicitud.Devuelta
                      select a.Id).AnyAsync(ct);
    }

    private static async Task<Usuario?> ActorEditor(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "expediente", "editar") ? actor : null;
    }

    /// <summary>Copia los campos de contenido de un atestado recien validado sobre el existente (mismo tipo).</summary>
    internal static void Aplicar(Atestado destino, Atestado origen)
    {
        switch (destino, origen)
        {
            case (GradoAcademico d, GradoAcademico o):
                d.NivelAcademicoId = o.NivelAcademicoId; d.InstitucionEducativaId = o.InstitucionEducativaId; d.PaisId = o.PaisId;
                d.Carrera = o.Carrera; d.Enfasis = o.Enfasis; d.Titulo = o.Titulo; d.FechaObtencion = o.FechaObtencion;
                d.NumeroTituloRegistro = o.NumeroTituloRegistro; d.ReconocimientoEquiparacion = o.ReconocimientoEquiparacion;
                d.IncorporacionColegio = o.IncorporacionColegio; d.FechaReconocimiento = o.FechaReconocimiento; d.OrigenLicenciatura = o.OrigenLicenciatura; break;
            case (Certificacion d, Certificacion o):
                d.Nombre = o.Nombre; d.EntidadEmisora = o.EntidadEmisora; d.NumeroCertificado = o.NumeroCertificado;
                d.EnlaceVerificacionEmisor = o.EnlaceVerificacionEmisor; d.FechaEmision = o.FechaEmision; d.FechaVencimiento = o.FechaVencimiento; break;
            case (Capacitacion d, Capacitacion o):
                d.Nombre = o.Nombre; d.EntidadOrganizadora = o.EntidadOrganizadora; d.Modalidad = o.Modalidad; d.Horas = o.Horas;
                d.FechaInicio = o.FechaInicio; d.FechaFin = o.FechaFin; d.AreaTematica = o.AreaTematica;
                d.Financiamiento = o.Financiamiento; d.Certificado = o.Certificado;
                d.FechaReconocimiento = o.FechaReconocimiento; d.FechaVencimiento = o.FechaVencimiento; break;
            case (ExperienciaLaboral d, ExperienciaLaboral o):
                d.Empleador = o.Empleador; d.Puesto = o.Puesto; d.SectorPublico = o.SectorPublico; d.Interna = o.Interna; d.Tipo = o.Tipo;
                d.Constancia = o.Constancia; d.FechaInicio = o.FechaInicio; d.FechaFin = o.FechaFin; d.Descripcion = o.Descripcion; break;
            case (Idioma d, Idioma o):
                d.Nombre = o.Nombre; d.Nivel = o.Nivel; d.Constancia = o.Constancia; d.Colegio = o.Colegio; d.NumeroCarne = o.NumeroCarne;
                d.EstadoColegiatura = o.EstadoColegiatura; d.FechaVencimientoColegiatura = o.FechaVencimientoColegiatura; break;
        }
    }

    private static async Task<Usuario?> ActorVerificador(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "atestados", "verificar") ? actor : null;
    }

    internal static async Task<IResult> Guardar<T>(IAtestadoRepositorio repo, long inst, IContextoUsuario usuario, T x,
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

    internal static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
