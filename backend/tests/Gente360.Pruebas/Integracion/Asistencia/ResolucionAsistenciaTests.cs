using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>Bandeja y resolucion de solicitudes de asistencia por jefatura / RH (alcance, separacion de deberes, aviso).</summary>
public class ResolucionAsistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record SolicitudDto(long Id, long PersonaId, long? UnidadId, string Estado, string? ResueltoPor,
        DateTimeOffset? FechaResolucion, string? MotivoResolucion);
    private record SolicitudNombresDto(long Id, long? MotivoId, string? MotivoNombre, string? PersonaNombre);
    private record ContextoNombresDto(SolicitudNombresDto Solicitud, string PersonaNombre);
    private record DiaDto(DateOnly Fecha, string Estado);
    private record EquipoItem(long PersonaId, string Nombre, long? UnidadId, List<DiaDto> Dias);
    private record EquipoPagina(List<EquipoItem> Items, int Total);

    private static readonly DateOnly Fecha = new(2025, 3, 3);

    private static async Task<long> Unidad(DatosTenant d, long inst, string codigo, long? jefe = null, long? padre = null)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = "U " + codigo, JefaturaPersonaId = jefe, PadreId = padre, Activo = true };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task SetJefe(DatosTenant d, long unidad, long jefe)
    {
        await using var db = d.Admin();
        (await db.Unidades.SingleAsync(x => x.Id == unidad)).JefaturaPersonaId = jefe;
        await db.SaveChangesAsync();
    }

    /// <summary>Persona activa; con unidad tambien un nombramiento vigente en ella (base del alcance de poblacion).</summary>
    private static async Task<long> Persona(DatosTenant d, long inst, string clave, long? unidad = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "ra-" + clave,
            Nombre = "N" + clave, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        if (unidad is { } u)
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = p.Id, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = u, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        return p.Id;
    }

    private static async Task<long> Solicitud(DatosTenant d, long inst, long persona, string solicitadoPor = "0")
    {
        await using var db = d.Admin();
        var s = new SolicitudAsistencia
        {
            InstitucionId = inst, PersonaId = persona, Fecha = Fecha, Tipo = TipoSolicitudAsistencia.JustificacionAusencia,
            Motivo = "Cita", Estado = EstadoSolicitudAsistencia.Solicitada, SolicitadoPor = solicitadoPor,
        };
        db.SolicitudesAsistencia.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task<EstadoSolicitudAsistencia> EstadoDe(PostgresFixture pg, long inst, long id)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        return (await new SolicitudAsistenciaRepositorio(db).ObtenerAsync(inst, id))!.Estado;
    }

    private static readonly (string, string)[] VerResolver = [("asistencia", "ver"), ("asistencia", "resolver")];
    private static readonly (string, string)[] Rh = [("asistencia", "ver"), ("asistencia", "resolver"), ("personas", "ver.todas")];

    [Fact]
    public async Task Jefatura_ve_solo_solicitudes_de_su_alcance()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-alcance");
        var jefe = await Persona(d, inst, "al-jefe");
        var uA = await Unidad(d, inst, "RA", jefe);
        var uB = await Unidad(d, inst, "RB");
        await using (var db = d.Admin())
        {
            // El jefe ocupa un nombramiento en A: su alcance es A (y descendientes), nunca B.
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = jefe, Puesto = "J", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = uA, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var enA = await Persona(d, inst, "al-a", uA);
        var enB = await Persona(d, inst, "al-b", uB);
        var sA = await Solicitud(d, inst, enA);
        var sB = await Solicitud(d, inst, enB);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@res-alcance.test", jefe, VerResolver), inst);

        var lista = (await (await c.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!;
        Assert.Equal(sA, Assert.Single(lista).Id);

        // Fuera de alcance: no se resuelve (404) y la solicitud queda intacta.
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{sB}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, sB));

        // Equipo: solo la gente de su unidad, con el estado diario (se sirve del snapshot de los dias cerrados).
        await using (var dbSnap = d.Admin())
        {
            dbSnap.DiasAsistencia.Add(new DiaAsistencia { InstitucionId = inst, PersonaId = enA, Fecha = Fecha, Estado = EstadoDia.AusenteInjustificado, Procesado = DateTimeOffset.UtcNow });
            await dbSnap.SaveChangesAsync();
        }
        var eq = await c.GetAsync($"/asistencia/equipo?desde={Fecha:yyyy-MM-dd}&hasta={Fecha:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, eq.StatusCode);
        var equipo = (await eq.Content.ReadFromJsonAsync<EquipoPagina>())!;
        Assert.Contains(equipo.Items, x => x.PersonaId == enA && x.Dias.Count == 1);
        Assert.DoesNotContain(equipo.Items, x => x.PersonaId == enB);
        // Filtrar por una unidad ajena no amplia el alcance.
        var ajena = (await (await c.GetAsync($"/asistencia/equipo?desde={Fecha:yyyy-MM-dd}&hasta={Fecha:yyyy-MM-dd}&unidadId={uB}"))
            .Content.ReadFromJsonAsync<EquipoPagina>())!;
        Assert.Empty(ajena.Items);
    }

    [Fact]
    public async Task Bandeja_trae_nombre_de_la_persona_y_del_motivo_aun_inactivo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-nombres");
        var rh = await Persona(d, inst, "nm-rh");
        var solicitante = await Persona(d, inst, "nm-sol");
        var sinMotivo = await Solicitud(d, inst, solicitante);
        long conMotivo, motivo;
        await using (var db = d.Admin())
        {
            var m = new MotivoAsistencia { InstitucionId = inst, Nombre = "Cita m\u00e9dica", AplicaA = "JustificacionAusencia", Activo = false };
            db.MotivosAsistencia.Add(m);
            await db.SaveChangesAsync();
            motivo = m.Id;
            var s = new SolicitudAsistencia
            {
                InstitucionId = inst, PersonaId = solicitante, Fecha = Fecha, Tipo = TipoSolicitudAsistencia.JustificacionAusencia,
                Motivo = "Control", MotivoId = motivo, Estado = EstadoSolicitudAsistencia.Solicitada, SolicitadoPor = "0",
            };
            db.SolicitudesAsistencia.Add(s);
            await db.SaveChangesAsync();
            conMotivo = s.Id;
        }
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-nombres.test", rh, Rh), inst);

        var lista = (await (await c.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudNombresDto>>())!;
        Assert.All(lista, x => Assert.Equal("Nnm-sol A", x.PersonaNombre));
        var fila = lista.Single(x => x.Id == conMotivo);
        Assert.Equal(motivo, fila.MotivoId);
        Assert.Equal("Cita m\u00e9dica", fila.MotivoNombre);   // el motivo esta inactivo y aun asi se nombra
        Assert.Null(lista.Single(x => x.Id == sinMotivo).MotivoNombre);

        var ctx = (await (await c.GetAsync($"/asistencia/solicitudes/{conMotivo}/contexto")).Content.ReadFromJsonAsync<ContextoNombresDto>())!;
        Assert.Equal("Cita m\u00e9dica", ctx.Solicitud.MotivoNombre);
        Assert.Equal("Nnm-sol A", ctx.Solicitud.PersonaNombre);
    }

    [Fact]
    public async Task Sin_permiso_da_403()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-403");
        var p = await Persona(d, inst, "403");
        var s = await Solicitud(d, inst, p);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@res-403.test", null, ("asistencia", "marcar")), inst);
        var soloVer = d.Cliente(await d.UsuarioPoblacion(inst, "v@res-403.test", null, ("asistencia", "ver"), ("personas", "ver.todas")), inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/asistencia/solicitudes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        // ver NO basta para resolver.
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, s));
    }

    [Fact]
    public async Task Actor_de_otra_institucion_no_ve_ni_resuelve()
    {
        var d = new DatosTenant(pg);
        var instA = await d.Institucion("res-inst-a");
        var instB = await d.Institucion("res-inst-b");
        var p = await Persona(d, instA, "inst-a");
        var s = await Solicitud(d, instA, p);
        var rhB = await d.UsuarioPoblacion(instB, "rh@res-inst-b.test", null, Rh);

        // En su propia institucion no existe esa solicitud: bandeja vacia y 404.
        var cB = d.Cliente(rhB, instB);
        Assert.Empty((await (await cB.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!);
        Assert.Equal(HttpStatusCode.NotFound, (await cB.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);

        // Apuntando a la institucion ajena con su token tampoco: el actor no pertenece a ese contexto.
        var cruzado = d.Cliente(rhB, instA);
        Assert.False((await cruzado.GetAsync("/asistencia/solicitudes")).IsSuccessStatusCode);
        Assert.False((await cruzado.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).IsSuccessStatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, instA, s));
    }

    [Fact]
    public async Task Aprobar_cambia_estado_y_sella_ResueltoPor_y_fecha()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-aprueba");
        var p = await Persona(d, inst, "ap");
        var s = await Solicitud(d, inst, p);
        var rh = await d.UsuarioPoblacion(inst, "rh@res-aprueba.test", null, Rh);
        var c = d.Cliente(rh, inst);

        var r = await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { MotivoResolucion = "Conforme" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<SolicitudDto>())!;
        Assert.Equal("Aprobada", dto.Estado);
        Assert.Equal(rh.ToString(), dto.ResueltoPor);
        Assert.NotNull(dto.FechaResolucion);
        Assert.Equal("Conforme", dto.MotivoResolucion);

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var g = (await new SolicitudAsistenciaRepositorio(db).ObtenerAsync(inst, s))!;
        Assert.Equal(EstadoSolicitudAsistencia.Aprobada, g.Estado);
        Assert.Equal(rh.ToString(), g.ResueltoPor);
        Assert.NotNull(g.FechaResolucion);

        // Ya resuelta: no se resuelve de nuevo (ni en el otro sentido).
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s}/rechazar", new { MotivoResolucion = "x" })).StatusCode);

        // Y sale de la bandeja de pendientes pero se ve con el filtro por estado.
        Assert.Empty((await (await c.GetAsync("/asistencia/solicitudes?estado=Solicitada")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!);
        Assert.Single((await (await c.GetAsync("/asistencia/solicitudes?estado=Aprobada")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!);
    }

    [Fact]
    public async Task Rechazar_exige_motivo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-rechaza");
        var p = await Persona(d, inst, "rz");
        var s = await Solicitud(d, inst, p);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-rechaza.test", null, Rh), inst);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s}/rechazar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s}/rechazar", new { MotivoResolucion = "  " })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, s));

        var r = await c.PostAsJsonAsync($"/asistencia/solicitudes/{s}/rechazar", new { MotivoResolucion = "Sin sustento" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<SolicitudDto>())!;
        Assert.Equal("Rechazada", dto.Estado);
        Assert.Equal("Sin sustento", dto.MotivoResolucion);
    }

    [Fact]
    public async Task Resolver_notifica_al_solicitante()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-notif");
        var p = await Persona(d, inst, "nt");
        var yo = await d.UsuarioPoblacion(inst, "yo@res-notif.test", p, ("asistencia", "marcar"));
        var rh = await d.UsuarioPoblacion(inst, "rh@res-notif.test", null, Rh);
        var s1 = await Solicitud(d, inst, p, yo.ToString());
        var s2 = await Solicitud(d, inst, p, yo.ToString());
        var c = d.Cliente(rh, inst);

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s1}/aprobar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s2}/rechazar", new { MotivoResolucion = "No procede" })).StatusCode);

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
                new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
            await gen.GenerarEventosAsync(inst, DateTimeOffset.UtcNow);
        }
        await using var lectura = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var n = await lectura.Notificaciones.AsNoTracking().Where(x => x.Tipo == "solicitud_asistencia_resuelta").ToListAsync();
        Assert.Equal(2, n.Count);
        Assert.All(n, x => Assert.Equal(yo, x.UsuarioId));
        Assert.DoesNotContain(n, x => x.UsuarioId == rh);
        Assert.Contains(n, x => x.EntidadId == s1.ToString() && x.Titulo.Contains("aprobada"));
        Assert.Contains(n, x => x.EntidadId == s2.ToString() && x.Titulo.Contains("rechazada"));
    }

    [Fact]
    public async Task Nadie_puede_resolver_su_propia_solicitud()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-propia");
        var jefe = await Persona(d, inst, "pr-jefe");
        var uA = await Unidad(d, inst, "PA", jefe);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = jefe, Puesto = "J", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = uA, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var persona = await Persona(d, inst, "pr-sub", uA);
        var usuarioJefe = await d.UsuarioPoblacion(inst, "jefe@res-propia.test", jefe, [("asistencia", "marcar"), .. VerResolver]);
        var cJefe = d.Cliente(usuarioJefe, inst);
        var ajena = await Solicitud(d, inst, persona);

        // La jefatura registra su PROPIA solicitud por el autoservicio.
        var alta = await cJefe.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "CorreccionMarca", Fecha, HoraEntradaPropuesta = "07:30:00", Motivo = "Cita m\u00e9dica" });
        Assert.Equal(HttpStatusCode.OK, alta.StatusCode);
        var propia = (await alta.Content.ReadFromJsonAsync<SolicitudDto>())!.Id;

        // No aparece en su bandeja (si la de su subordinado) ...
        var bandeja = (await (await cJefe.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!;
        Assert.DoesNotContain(bandeja, x => x.Id == propia);
        Assert.Contains(bandeja, x => x.Id == ajena);

        // ... y ni aprobar ni rechazar proceden (409); sigue pendiente.
        Assert.Equal(HttpStatusCode.Conflict, (await cJefe.PostAprobarJsonAsync($"/asistencia/solicitudes/{propia}/aprobar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cJefe.PostAsJsonAsync($"/asistencia/solicitudes/{propia}/rechazar", new { MotivoResolucion = "x" })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, propia));

        // Escala a RH: la ve y la resuelve.
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-propia.test", null, Rh), inst);
        Assert.Contains((await (await rh.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!, x => x.Id == propia);
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAprobarJsonAsync($"/asistencia/solicitudes/{propia}/aprobar", new { })).StatusCode);

        // RH con persona ligada tampoco resuelve la suya.
        var personaRh = await Persona(d, inst, "pr-rh");
        var usuarioRh = await d.UsuarioPoblacion(inst, "rh2@res-propia.test", personaRh, [("asistencia", "marcar"), .. Rh]);
        var cRh = d.Cliente(usuarioRh, inst);
        var propiaRh = (await (await cRh.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "CorreccionMarca", Fecha, HoraEntradaPropuesta = "07:30:00", Motivo = "Tr\u00e1mite" })).Content.ReadFromJsonAsync<SolicitudDto>())!.Id;
        Assert.Equal(HttpStatusCode.Conflict, (await cRh.PostAprobarJsonAsync($"/asistencia/solicitudes/{propiaRh}/aprobar", new { })).StatusCode);
        Assert.DoesNotContain((await (await cRh.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!, x => x.Id == propiaRh);
    }

    [Fact]
    public async Task Unidad_sin_jefatura_la_resuelve_RH_y_no_otra_jefatura()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-sinjefe");
        var otroJefe = await Persona(d, inst, "sj-otro");
        var uOtra = await Unidad(d, inst, "SO", otroJefe);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = otroJefe, Puesto = "J", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = uOtra, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var uHuerfana = await Unidad(d, inst, "SH"); // sin jefatura
        var persona = await Persona(d, inst, "sj-p", uHuerfana);
        var s = await Solicitud(d, inst, persona);

        // La jefatura de otra unidad no la ve ni la resuelve.
        var cOtro = d.Cliente(await d.UsuarioPoblacion(inst, "otro@res-sinjefe.test", otroJefe, VerResolver), inst);
        Assert.Empty((await (await cOtro.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);

        // RH (asistencia.resolver con alcance institucional) la ve y la resuelve.
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-sinjefe.test", null, Rh), inst);
        Assert.Equal(s, Assert.Single((await (await rh.GetAsync("/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!).Id);
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Aprobada, await EstadoDe(pg, inst, s));
    }

    // ---- Delegacion (aditiva): el delegado vigente de la jefatura inmediata tambien puede resolver ----

    /// <summary>Unidad con jefatura vigente (tabla JefaturaUnidad) y un subordinado con solicitud pendiente.</summary>
    private static async Task<(long Jefe, long Persona, long Solicitud)> EscenarioDelegacion(DatosTenant d, long inst, string k)
    {
        var jefe = await Persona(d, inst, k + "-jefe");
        var u = await Unidad(d, inst, "D" + k);
        var persona = await Persona(d, inst, k + "-sub", u);
        await using (var db = d.Admin())
        {
            db.JefaturasUnidad.Add(new Gente360.Dominio.Organigrama.JefaturaUnidad
            {
                InstitucionId = inst, UnidadId = u, PersonaId = jefe, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        return (jefe, persona, await Solicitud(d, inst, persona));
    }

    private static async Task Delegar(DatosTenant d, long inst, long delegante, long suplente, DateOnly desde, DateOnly? hasta,
        Gente360.Dominio.Organigrama.AlcanceDelegacion alcance = Gente360.Dominio.Organigrama.AlcanceDelegacion.Todos, string? tramite = null)
    {
        await using var db = d.Admin();
        db.DelegacionesAprobacion.Add(new Gente360.Dominio.Organigrama.DelegacionAprobacion
        {
            InstitucionId = inst, PersonaDeleganteId = delegante, PersonaSuplenteId = suplente, Alcance = alcance, TipoTramite = tramite,
            VigenciaDesde = desde, VigenciaHasta = hasta, Motivo = Gente360.Dominio.Organigrama.MotivoDelegacion.Vacaciones,
            Origen = Gente360.Dominio.Organigrama.OrigenDelegacion.Manual, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Delegado_vigente_de_la_jefatura_inmediata_puede_aprobar_y_rechazar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-deleg-ok");
        var (jefe, sub, s1) = await EscenarioDelegacion(d, inst, "ok");
        var s2 = await Solicitud(d, inst, sub);
        var suplente = await Persona(d, inst, "ok-sup"); // sin unidad: fuera del alcance de poblacion
        await Delegar(d, inst, jefe, suplente, new DateOnly(2025, 3, 1), null); // vigente HOY
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "sup@res-deleg-ok.test", suplente, VerResolver), inst);

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s1}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Aprobada, await EstadoDe(pg, inst, s1));
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s2}/rechazar", new { MotivoResolucion = "No procede" })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Rechazada, await EstadoDe(pg, inst, s2));
    }

    [Fact]
    public async Task Delegado_de_alcance_PorTramite_asistencia_aprueba_pero_otro_tramite_no()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-deleg-tr");
        var (jefe, _, s) = await EscenarioDelegacion(d, inst, "tr");
        var okSup = await Persona(d, inst, "tr-ok");
        var otroSup = await Persona(d, inst, "tr-otro");
        await Delegar(d, inst, jefe, okSup, new DateOnly(2025, 1, 1), null, Gente360.Dominio.Organigrama.AlcanceDelegacion.PorTramite, "asistencia");
        await Delegar(d, inst, jefe, otroSup, new DateOnly(2025, 1, 1), null, Gente360.Dominio.Organigrama.AlcanceDelegacion.PorTramite, "vacaciones");
        var cOtro = d.Cliente(await d.UsuarioPoblacion(inst, "otro@res-deleg-tr.test", otroSup, VerResolver), inst);
        var cOk = d.Cliente(await d.UsuarioPoblacion(inst, "ok@res-deleg-tr.test", okSup, VerResolver), inst);

        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, s));
        Assert.Equal(HttpStatusCode.OK, (await cOk.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
    }

    [Fact]
    public async Task Delegado_con_vigencia_fuera_de_la_fecha_no_puede_resolver()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-deleg-fuera");
        var (jefe, _, s) = await EscenarioDelegacion(d, inst, "fu"); // solicitud con Fecha = 2025-03-03
        var vencida = await Persona(d, inst, "fu-venc");
        var futura = await Persona(d, inst, "fu-fut");
        var cierreExacto = await Persona(d, inst, "fu-hasta");
        await Delegar(d, inst, jefe, vencida, new DateOnly(2025, 1, 1), new DateOnly(2025, 2, 1));
        await Delegar(d, inst, jefe, futura, new DateOnly(2999, 1, 1), null); // aun no inicia
        await Delegar(d, inst, jefe, cierreExacto, new DateOnly(2025, 1, 1), Fecha); // [desde, hasta): hasta es exclusivo

        foreach (var (sup, mail) in new[] { (vencida, "v"), (futura, "f"), (cierreExacto, "h") })
        {
            var c = d.Cliente(await d.UsuarioPoblacion(inst, $"{mail}@res-deleg-fuera.test", sup, VerResolver), inst);
            Assert.Equal(HttpStatusCode.NotFound, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s}/rechazar", new { MotivoResolucion = "x" })).StatusCode);
        }
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, s));
    }

    [Fact]
    public async Task Delegacion_vigente_a_la_fecha_de_la_solicitud_pero_vencida_hoy_no_autoriza()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-deleg-hoy");
        var (jefe, _, s) = await EscenarioDelegacion(d, inst, "hy"); // solicitud con Fecha = 2025-03-03
        var suplente = await Persona(d, inst, "hy-sup");
        await Delegar(d, inst, jefe, suplente, new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 10)); // cubre la fecha, no hoy
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "sup@res-deleg-hoy.test", suplente, VerResolver), inst);

        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, s));
    }

    [Fact]
    public async Task Delegado_conserva_separacion_de_deberes_y_no_resuelve_la_solicitud_de_su_delegante()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-deleg-sod");
        var (jefe, _, _) = await EscenarioDelegacion(d, inst, "sd");
        var suplente = await Persona(d, inst, "sd-sup");
        await Delegar(d, inst, jefe, suplente, new DateOnly(2025, 1, 1), null);
        var usuario = await d.UsuarioPoblacion(inst, "sup@res-deleg-sod.test", suplente, VerResolver);
        var c = d.Cliente(usuario, inst);

        // La solicitud del propio delegado: 409 aunque sea delegado (separacion de deberes intacta).
        var propia = await Solicitud(d, inst, suplente, usuario.ToString());
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{propia}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, propia));

        // La solicitud de la propia jefatura sigue escalando a RH: el suplente no la resuelve.
        var deLaJefatura = await Solicitud(d, inst, jefe);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{deLaJefatura}/aprobar", new { })).StatusCode);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-deleg-sod.test", null, Rh), inst);
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAprobarJsonAsync($"/asistencia/solicitudes/{deLaJefatura}/aprobar", new { })).StatusCode);
    }

    // ---- Rediseno de la bandeja: historico + contexto real del dia + adjuntos (Tarea 13) ----

    private record MarcaCtxDto(long Id, string Tipo, DateTimeOffset Momento, double? Latitud, double? Longitud, bool? DentroDelSitio,
        long? SitioTrabajoId, int? DistanciaMetros);
    private record DiaCtxDto(string Estado, string Fuente, int? MinutosTarde);
    private record JornadaCtxDto(TimeOnly? EntradaEsperada, TimeOnly? SalidaEsperada, int? ToleranciaEntradaMinutos, int? ToleranciaSalidaMinutos);
    private record SitioCtxDto(long Id, string Nombre, int RadioMetros);
    private record AdjuntoCtxDto(long Id, string Nombre, long TamanoBytes);
    private record ContextoDto(SolicitudDto Solicitud, string PersonaNombre, DiaCtxDto Dia, JornadaCtxDto Jornada,
        List<MarcaCtxDto> Marcas, SitioCtxDto? Sitio, List<AdjuntoCtxDto> Adjuntos);

    private static MultipartFormDataContent Archivo(string nombre = "constancia.pdf")
    {
        var f = new MultipartFormDataContent();
        var c = new ByteArrayContent([1, 2, 3, 4]);
        c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        f.Add(c, "archivo", nombre);
        return f;
    }

    [Fact]
    public async Task Historico_lista_las_resueltas_y_no_las_pendientes()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-hist");
        var p = await Persona(d, inst, "hist");
        var pendiente = await Solicitud(d, inst, p);
        var aprobada = await Solicitud(d, inst, p);
        var rechazada = await Solicitud(d, inst, p);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-hist.test", null, Rh), inst);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{aprobada}/aprobar", new { MotivoResolucion = "Conforme" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{rechazada}/rechazar", new { MotivoResolucion = "No procede" })).StatusCode);

        var hist = (await (await c.GetAsync("/asistencia/solicitudes?historico=true")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!;
        Assert.Equal(new[] { aprobada, rechazada }.OrderBy(x => x), hist.Select(x => x.Id).OrderBy(x => x));
        Assert.DoesNotContain(hist, x => x.Id == pendiente);
        Assert.All(hist, x => Assert.NotNull(x.FechaResolucion));
        // Mas reciente primero.
        Assert.Equal(rechazada, hist[0].Id);

        var pend = (await (await c.GetAsync("/asistencia/solicitudes?estado=Solicitada")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!;
        Assert.Equal(pendiente, Assert.Single(pend).Id);
    }

    [Fact]
    public async Task Historico_respeta_alcance_y_no_cruza_instituciones()
    {
        var d = new DatosTenant(pg);
        var instA = await d.Institucion("res-hist-a");
        var instB = await d.Institucion("res-hist-b");
        var jefe = await Persona(d, instA, "ha-jefe");
        var uA = await Unidad(d, instA, "HA", jefe);
        var uB = await Unidad(d, instA, "HB");
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = instA, PersonaId = jefe, Puesto = "J", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = uA, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var enA = await Persona(d, instA, "ha-a", uA);
        var enB = await Persona(d, instA, "ha-b", uB);
        var sA = await Solicitud(d, instA, enA);
        var sB = await Solicitud(d, instA, enB);
        var rhA = d.Cliente(await d.UsuarioPoblacion(instA, "rh@res-hist-a.test", null, Rh), instA);
        Assert.Equal(HttpStatusCode.OK, (await rhA.PostAprobarJsonAsync($"/asistencia/solicitudes/{sA}/aprobar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rhA.PostAprobarJsonAsync($"/asistencia/solicitudes/{sB}/aprobar", new { })).StatusCode);

        var cJefe = d.Cliente(await d.UsuarioPoblacion(instA, "jefe@res-hist-a.test", jefe, VerResolver), instA);
        var hist = (await (await cJefe.GetAsync("/asistencia/solicitudes?historico=true")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!;
        Assert.Equal(sA, Assert.Single(hist).Id);

        var rhB = d.Cliente(await d.UsuarioPoblacion(instB, "rh@res-hist-b.test", null, Rh), instB);
        Assert.Empty((await (await rhB.GetAsync("/asistencia/solicitudes?historico=true")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!);
    }

    /// <summary>Funcionario con jornada 07:30-16:00 (tolerancia 10), sitio asignado y una solicitud con un adjunto subido por el.</summary>
    private async Task<(long Inst, long Persona, long Solicitud, long Sitio, long DocId, DatosTenant D)> EscenarioContexto(string slug)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(slug);
        var persona = await Persona(d, inst, slug);
        long sitio;
        await using (var db = d.Admin())
        {
            var j = new Jornada { InstitucionId = inst, Nombre = "Diurna", Codigo = "DIURNA", ToleranciaEntradaMinutos = 10, ToleranciaSalidaMinutos = 10, Activo = true };
            db.Jornadas.Add(j);
            var st = new SitioTrabajo { InstitucionId = inst, Nombre = "Sede", Latitud = 9.93, Longitud = -84.08, RadioMetros = 150, Activo = true };
            db.SitiosTrabajo.Add(st);
            await db.SaveChangesAsync();
            sitio = st.Id;
            foreach (var ds in Enum.GetValues<DiaSemana>())
                db.JornadaDias.Add(new JornadaDia
                {
                    InstitucionId = inst, JornadaId = j.Id, DiaSemana = ds, EsLaborable = ds <= DiaSemana.Viernes,
                    HoraEntrada = new TimeOnly(7, 30), HoraSalida = new TimeOnly(16, 0),
                    InicioAlmuerzo = new TimeOnly(12, 0), FinAlmuerzo = new TimeOnly(13, 0),
                });
            db.AsignacionesJornada.Add(new AsignacionJornada { InstitucionId = inst, PersonaId = persona, JornadaId = j.Id, VigenciaDesde = new DateOnly(2020, 1, 1) });
            db.AsignacionesSitio.Add(new AsignacionSitio { InstitucionId = inst, SitioTrabajoId = st.Id, PersonaId = persona, VigenciaDesde = new DateOnly(2020, 1, 1) });
            // Entrada 07:50 CR (13:50Z) a ~1.1 km del sitio: fuera de la geocerca.
            db.Marcas.Add(new Marca
            {
                InstitucionId = inst, PersonaId = persona, Fecha = Fecha, Momento = new DateTimeOffset(2025, 3, 3, 13, 50, 0, TimeSpan.Zero),
                Tipo = TipoMarca.Entrada, Origen = OrigenMarca.Movil, CreadoPor = "t", Latitud = 9.94, Longitud = -84.08,
                ExactitudMetros = 20, SitioTrabajoId = st.Id, DentroDelSitio = false,
            });
            db.DiasAsistencia.Add(new DiaAsistencia
            {
                InstitucionId = inst, PersonaId = persona, Fecha = Fecha, Estado = EstadoDia.Tardia, MinutosTarde = 20,
                HoraEntradaEfectiva = new TimeOnly(7, 50), Procesado = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var yo = d.Cliente(await d.UsuarioPoblacion(inst, $"yo@{slug}.test", persona, ("asistencia", "marcar")), inst);
        var alta = await yo.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "CorreccionMarca", Fecha, HoraEntradaPropuesta = "07:30:00", Motivo = "Tr\u00e1fico" });
        Assert.Equal(HttpStatusCode.OK, alta.StatusCode);
        var sid = (await alta.Content.ReadFromJsonAsync<SolicitudDto>())!.Id;
        var up = await yo.PostAsync($"/me/asistencia/solicitudes/{sid}/adjuntos", Archivo());
        Assert.Equal(HttpStatusCode.Created, up.StatusCode);
        var doc = (await up.Content.ReadFromJsonAsync<AdjuntoCtxDto>())!;
        return (inst, persona, sid, sitio, doc.Id, d);
    }

    [Fact]
    public async Task Contexto_trae_marcas_estado_jornada_ubicacion_distancia_y_adjuntos()
    {
        var (inst, _, sid, sitio, docId, d) = await EscenarioContexto("res-ctx");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-ctx.test", null, Rh), inst);

        var r = await c.GetAsync($"/asistencia/solicitudes/{sid}/contexto");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var ctx = (await r.Content.ReadFromJsonAsync<ContextoDto>())!;
        Assert.Equal(sid, ctx.Solicitud.Id);
        Assert.False(string.IsNullOrWhiteSpace(ctx.PersonaNombre));

        // Marca real con ubicacion, sitio y distancia Haversine (~1.1 km, fuera del radio de 150 m).
        var m = Assert.Single(ctx.Marcas);
        Assert.Equal("Entrada", m.Tipo);
        Assert.Equal(sitio, m.SitioTrabajoId);
        Assert.False(m.DentroDelSitio);
        var esperada = (int)Math.Round(EvaluadorGeocerca.DistanciaMetros(9.94, -84.08, 9.93, -84.08));
        Assert.Equal(esperada, m.DistanciaMetros);
        Assert.InRange(m.DistanciaMetros!.Value, 1000, 1200);
        Assert.Equal(sitio, ctx.Sitio!.Id);
        Assert.Equal(150, ctx.Sitio.RadioMetros);

        // Estado: snapshot del dia; jornada con horario esperado y tolerancia.
        Assert.Equal("Tardia", ctx.Dia.Estado);
        Assert.Equal("Snapshot", ctx.Dia.Fuente);
        Assert.Equal(20, ctx.Dia.MinutosTarde);
        Assert.Equal(new TimeOnly(7, 30), ctx.Jornada.EntradaEsperada);
        Assert.Equal(new TimeOnly(16, 0), ctx.Jornada.SalidaEsperada);
        Assert.Equal(10, ctx.Jornada.ToleranciaEntradaMinutos);

        // Adjunto del funcionario visible para quien resuelve, y descargable por el endpoint de la bandeja.
        Assert.Equal(docId, Assert.Single(ctx.Adjuntos).Id);
        var dl = await c.GetAsync($"/asistencia/solicitudes/{sid}/adjuntos/{docId}");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await dl.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Contexto_sin_snapshot_calcula_en_vivo()
    {
        var (inst, persona, sid, _, _, d) = await EscenarioContexto("res-ctx-vivo");
        await using (var db = d.Admin())
        {
            db.DiasAsistencia.RemoveRange(db.DiasAsistencia.Where(x => x.PersonaId == persona));
            await db.SaveChangesAsync();
        }
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-ctx-vivo.test", null, Rh), inst);
        var ctx = (await (await c.GetAsync($"/asistencia/solicitudes/{sid}/contexto")).Content.ReadFromJsonAsync<ContextoDto>())!;
        Assert.Equal("EnVivo", ctx.Dia.Fuente);
        Assert.Equal(new TimeOnly(7, 30), ctx.Jornada.EntradaEsperada);
    }

    [Fact]
    public async Task Contexto_y_adjuntos_respetan_alcance_propia_institucion_y_permiso()
    {
        var (inst, persona, sid, _, docId, d) = await EscenarioContexto("res-ctx-aut");
        var otraInst = await d.Institucion("res-ctx-aut-b");

        // Otra institucion: 404 (la solicitud no existe en su contexto).
        var rhOtra = d.Cliente(await d.UsuarioPoblacion(otraInst, "rh@res-ctx-aut-b.test", null, Rh), otraInst);
        Assert.Equal(HttpStatusCode.NotFound, (await rhOtra.GetAsync($"/asistencia/solicitudes/{sid}/contexto")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rhOtra.GetAsync($"/asistencia/solicitudes/{sid}/adjuntos/{docId}")).StatusCode);

        // Jefatura de otra unidad (fuera de alcance): 404 y sin acceso al adjunto.
        var otroJefe = await Persona(d, inst, "aut-otro");
        var uOtra = await Unidad(d, inst, "AO", otroJefe);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = otroJefe, Puesto = "J", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = uOtra, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var cOtro = d.Cliente(await d.UsuarioPoblacion(inst, "otro@res-ctx-aut.test", otroJefe, VerResolver), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.GetAsync($"/asistencia/solicitudes/{sid}/contexto")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cOtro.GetAsync($"/asistencia/solicitudes/{sid}/adjuntos/{docId}")).StatusCode);

        // Sin permiso de asistencia: 403.
        var sinPermiso = d.Cliente(await d.UsuarioPoblacion(inst, "x@res-ctx-aut.test", null, ("asistencia", "marcar")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/asistencia/solicitudes/{sid}/contexto")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/asistencia/solicitudes/{sid}/adjuntos/{docId}")).StatusCode);

        // Documentos con OBJETO REAL en el almacen (copian la referencia del adjunto legitimo): sin el filtro de amarre/confidencialidad
        // del endpoint, cada uno se descargaria con 200. Cada escenario rompe UNA condicion distinta.
        var otraSolicitud = await Solicitud(d, inst, persona);
        var otraPersona = await Persona(d, inst, "aut-otra-persona");
        var (aId, bId, cId, dId) = (0L, 0L, 0L, 0L);
        await using (var db = d.Admin())
        {
            var legit = await db.Documentos.AsNoTracking().SingleAsync(x => x.Id == docId);
            async Task<long> Copia(Action<Gente360.Dominio.Documentos.Documento> ajuste)
            {
                var x = new Gente360.Dominio.Documentos.Documento
                {
                    InstitucionId = inst, PersonaId = legit.PersonaId, TipoDocumentalId = legit.TipoDocumentalId, Nombre = "copia.pdf",
                    HuellaSha256 = legit.HuellaSha256, ReferenciaObjeto = legit.ReferenciaObjeto, TamanoBytes = legit.TamanoBytes,
                    Confidencialidad = legit.Confidencialidad, EntidadTipo = legit.EntidadTipo, EntidadId = legit.EntidadId, Fecha = DateTimeOffset.UtcNow,
                };
                ajuste(x);
                db.Documentos.Add(x);
                await db.SaveChangesAsync();
                return x.Id;
            }
            aId = await Copia(x => x.EntidadId = otraSolicitud);                 // (a) EntidadId de OTRA solicitud
            bId = await Copia(x => x.EntidadTipo = "capacitaciones");            // (b) entidad tipo equivocado
            cId = await Copia(x => x.PersonaId = otraPersona);                   // (c) otra persona, misma entidad e id
            dId = await Copia(x => x.Confidencialidad = "confidencial");         // (d) adjunto legitimo pero confidencial
        }
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-ctx-aut.test", null, Rh), inst);
        // Control: el adjunto legitimo SI se sirve con esa misma persona RH (el 404 de abajo es por el filtro, no por el almacen).
        Assert.Equal(HttpStatusCode.OK, (await rh.GetAsync($"/asistencia/solicitudes/{sid}/adjuntos/{docId}")).StatusCode);
        foreach (var malo in new[] { aId, bId, cId, dId })
            Assert.Equal(HttpStatusCode.NotFound, (await rh.GetAsync($"/asistencia/solicitudes/{sid}/adjuntos/{malo}")).StatusCode);
        var ctx = (await (await rh.GetAsync($"/asistencia/solicitudes/{sid}/contexto")).Content.ReadFromJsonAsync<ContextoDto>())!;
        Assert.Equal(docId, Assert.Single(ctx.Adjuntos).Id);
    }

    [Fact]
    public async Task Descarga_de_adjunto_delegado_vigente_200_y_delegado_vencido_404()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-ctx-dl");
        var (jefe, sub, s) = await EscenarioDelegacion(d, inst, "dl");
        var yo = d.Cliente(await d.UsuarioPoblacion(inst, "sub@res-ctx-dl.test", sub, ("asistencia", "marcar")), inst);
        var up = await yo.PostAsync($"/me/asistencia/solicitudes/{s}/adjuntos", Archivo());
        Assert.Equal(HttpStatusCode.Created, up.StatusCode);
        var docId = (await up.Content.ReadFromJsonAsync<AdjuntoCtxDto>())!.Id;

        var vigente = await Persona(d, inst, "dl-vig");
        var vencido = await Persona(d, inst, "dl-venc");
        await Delegar(d, inst, jefe, vigente, new DateOnly(2025, 3, 1), null);
        await Delegar(d, inst, jefe, vencido, new DateOnly(2025, 1, 1), new DateOnly(2025, 2, 1));
        var cVig = d.Cliente(await d.UsuarioPoblacion(inst, "vig@res-ctx-dl.test", vigente, VerResolver), inst);
        var cVen = d.Cliente(await d.UsuarioPoblacion(inst, "ven@res-ctx-dl.test", vencido, VerResolver), inst);

        var ok = await cVig.GetAsync($"/asistencia/solicitudes/{s}/adjuntos/{docId}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await ok.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await cVen.GetAsync($"/asistencia/solicitudes/{s}/adjuntos/{docId}")).StatusCode);
    }

    [Fact]
    public async Task Contexto_de_la_propia_solicitud_no_se_sirve_y_el_delegado_vigente_si_lo_ve()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-ctx-del");
        var (jefe, sub, s) = await EscenarioDelegacion(d, inst, "cx");
        var suplente = await Persona(d, inst, "cx-sup");
        await Delegar(d, inst, jefe, suplente, new DateOnly(2025, 3, 1), null);
        var usuario = await d.UsuarioPoblacion(inst, "sup@res-ctx-del.test", suplente, VerResolver);
        var c = d.Cliente(usuario, inst);

        // Delegado vigente HOY: ve el contexto de la solicitud que puede resolver.
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/asistencia/solicitudes/{s}/contexto")).StatusCode);
        // La propia no se sirve (separacion de deberes: no entra a su bandeja).
        var propia = await Solicitud(d, inst, suplente, usuario.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/asistencia/solicitudes/{propia}/contexto")).StatusCode);
        // Delegacion vencida: 404.
        var vencida = await Persona(d, inst, "cx-venc");
        await Delegar(d, inst, jefe, vencida, new DateOnly(2025, 1, 1), new DateOnly(2025, 2, 1));
        var cV = d.Cliente(await d.UsuarioPoblacion(inst, "v@res-ctx-del.test", vencida, VerResolver), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await cV.GetAsync($"/asistencia/solicitudes/{s}/contexto")).StatusCode);
        Assert.NotEqual(0, sub);
    }

    [Fact]
    public async Task Sin_token_da_401()
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/asistencia/solicitudes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/asistencia/equipo?desde=2027-03-01&hasta=2027-03-02")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAprobarJsonAsync("/asistencia/solicitudes/1/aprobar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/asistencia/solicitudes/1/rechazar", new { MotivoResolucion = "x" })).StatusCode);
    }

    // Inc 22: step-up en el aprobar de asistencia (rechazar no lo exige).
    [Fact]
    public async Task StepUp_aprobar_sin_cabeceras_400_y_con_clave_correcta_aprueba()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-su");
        var p = await Persona(d, inst, "su");
        var s = await Solicitud(d, inst, p);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "rh@res-su.test", null, Rh), inst);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Solicitada, await EstadoDe(pg, inst, s));

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarJsonAsync($"/asistencia/solicitudes/{s}/aprobar", new { })).StatusCode);
        Assert.Equal(EstadoSolicitudAsistencia.Aprobada, await EstadoDe(pg, inst, s));
    }
}
