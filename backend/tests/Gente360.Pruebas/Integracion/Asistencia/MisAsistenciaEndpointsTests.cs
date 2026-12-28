using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Gente360.Infraestructura.Comun;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>Autoservicio del funcionario: estado diario propio y ciclo de solicitudes (correccion/justificacion).</summary>
public class MisAsistenciaEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record DiaDto(DateOnly Fecha, string Estado);
    private record MiAsistenciaDto(List<DiaDto> Dias, List<MarcaDto> Marcas);
    private record MarcaDto(long Id, string Tipo);
    private record SolicitudDto(long Id, long PersonaId, DateOnly Fecha, string Tipo, TimeOnly? HoraEntradaPropuesta,
        TimeOnly? HoraSalidaPropuesta, string Motivo, string Estado);
    private record SolicitudMotivoDto(long Id, long? MotivoId, string? MotivoNombre);

    private static async Task<long> Persona(DatosTenant d, long inst, string clave, long? unidad = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "mia-" + clave,
            Nombre = "N", PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Jornada 7:30-16:00 los 7 dias (siempre laborable) asignada desde 2020.</summary>
    private static async Task JornadaSiempreLaborable(DatosTenant d, long inst, long persona)
    {
        await using var db = d.Admin();
        var j = new Jornada { InstitucionId = inst, Nombre = "Todos", Codigo = "TODOS", Activo = true };
        db.Jornadas.Add(j);
        await db.SaveChangesAsync();
        foreach (var ds in Enum.GetValues<DiaSemana>())
            db.JornadaDias.Add(new JornadaDia
            {
                InstitucionId = inst, JornadaId = j.Id, DiaSemana = ds, EsLaborable = true,
                HoraEntrada = new TimeOnly(7, 30), HoraSalida = new TimeOnly(16, 0),
            });
        db.AsignacionesJornada.Add(new AsignacionJornada
        {
            InstitucionId = inst, PersonaId = persona, JornadaId = j.Id, VigenciaDesde = new DateOnly(2020, 1, 1),
        });
        await db.SaveChangesAsync();
    }

    private static readonly DateOnly Fecha = new(2025, 3, 3);

    private static object Correccion(string motivo = "Olvid\u00e9 marcar") =>
        new { Tipo = "CorreccionMarca", Fecha, HoraEntradaPropuesta = "07:30:00", HoraSalidaPropuesta = (string?)null, Motivo = motivo };

    [Fact]
    public async Task GET_me_asistencia_devuelve_el_estado_diario_del_actor()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-get");
        var persona = await Persona(d, inst, "get");
        await JornadaSiempreLaborable(d, inst, persona);
        await using (var db = d.Admin())
        {
            db.Marcas.Add(new Marca
            {
                InstitucionId = inst, PersonaId = persona, Fecha = Fecha, Tipo = TipoMarca.Entrada, Origen = OrigenMarca.Web,
                Momento = new DateTimeOffset(2025, 3, 3, 13, 30, 0, TimeSpan.Zero), CreadoPor = "1",
            });
            await db.SaveChangesAsync();
        }
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-get.test", persona, ("asistencia", "marcar")), inst);

        var r = await c.GetAsync($"/me/asistencia?desde={Fecha:yyyy-MM-dd}&hasta={Fecha.AddDays(1):yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<MiAsistenciaDto>())!;
        Assert.Equal(2, dto.Dias.Count);
        Assert.Equal(Fecha, dto.Dias[0].Fecha);
        Assert.Equal("MarcaIncompleta", dto.Dias[0].Estado);
        Assert.Equal("AusenteInjustificado", dto.Dias[1].Estado);
        Assert.Equal("Entrada", Assert.Single(dto.Marcas).Tipo);
    }

    [Fact]
    public async Task Hoy_sin_marcas_no_se_expone_como_AusenteInjustificado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-hoy");
        var persona = await Persona(d, inst, "hoy");
        await JornadaSiempreLaborable(d, inst, persona);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-hoy.test", persona, ("asistencia", "marcar")), inst);

        var hoy = new RelojCR(TimeProvider.System).HoyCR();
        var r = await c.GetAsync($"/me/asistencia?desde={hoy:yyyy-MM-dd}&hasta={hoy:yyyy-MM-dd}");
        var dto = (await r.Content.ReadFromJsonAsync<MiAsistenciaDto>())!;
        var dia = Assert.Single(dto.Dias);
        Assert.NotEqual("AusenteInjustificado", dia.Estado);
        Assert.Equal("EnCurso", dia.Estado);
    }

    [Fact]
    public async Task Funcionario_crea_correccion_y_queda_Solicitada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-crea");
        var persona = await Persona(d, inst, "crea");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-crea.test", persona, ("asistencia", "marcar")), inst);

        var r = await c.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SolicitudDto>())!;
        Assert.Equal("Solicitada", s.Estado);
        Assert.Equal(persona, s.PersonaId);
        Assert.Equal(new TimeOnly(7, 30), s.HoraEntradaPropuesta);

        // Validaciones de forma.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion(" "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "CorreccionMarca", Fecha, Motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "CorreccionMarca", Fecha })).StatusCode);
    }

    private static async Task<long> Motivo(DatosTenant d, long inst, string nombre, string aplicaA, bool activo = true)
    {
        await using var db = d.Admin();
        var m = new MotivoAsistencia { InstitucionId = inst, Nombre = nombre, AplicaA = aplicaA, Activo = activo };
        db.MotivosAsistencia.Add(m);
        await db.SaveChangesAsync();
        return m.Id;
    }

    [Fact]
    public async Task Justificacion_tardia_con_motivo_persiste_tipo_y_motivo_sin_horas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-jt");
        var persona = await Persona(d, inst, "jt");
        var motivo = await Motivo(d, inst, "Cita m\u00e9dica", "JustificacionTardia,JustificacionAusencia");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-jt.test", persona, ("asistencia", "marcar")), inst);

        var r = await c.PostAsJsonAsync("/me/asistencia/solicitudes", new { Tipo = "JustificacionTardia", Fecha, MotivoId = motivo });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SolicitudDto>())!;
        Assert.Equal("JustificacionTardia", s.Tipo);
        Assert.Null(s.HoraEntradaPropuesta);
        Assert.Null(s.HoraSalidaPropuesta);

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var g = await new SolicitudAsistenciaRepositorio(db).ObtenerAsync(inst, s.Id);
        Assert.Equal(TipoSolicitudAsistencia.JustificacionTardia, g!.Tipo);
        Assert.Equal(motivo, g.MotivoId);
        Assert.Equal("Cita m\u00e9dica", g.Motivo);
    }

    [Theory]
    [InlineData("JustificacionTardia")]
    [InlineData("JustificacionSalidaTemprana")]
    [InlineData("JustificacionAusencia")]
    public async Task Justificaciones_sin_motivo_del_catalogo_son_400(string tipo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-sm-" + tipo[13..16].ToLowerInvariant());
        var persona = await Persona(d, inst, "sm-" + tipo);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-sm-" + tipo[13..16].ToLowerInvariant() + ".test", persona, ("asistencia", "marcar")), inst);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = tipo, Fecha, Motivo = "texto libre" })).StatusCode);
    }

    [Fact]
    public async Task Motivo_que_no_aplica_al_tipo_inexistente_o_inactivo_es_400()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-ma");
        var persona = await Persona(d, inst, "ma");
        var soloAusencia = await Motivo(d, inst, "Solo ausencia", "JustificacionAusencia");
        var inactivo = await Motivo(d, inst, "Inactivo", "JustificacionTardia", activo: false);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-ma.test", persona, ("asistencia", "marcar")), inst);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "JustificacionTardia", Fecha, MotivoId = soloAusencia })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "JustificacionTardia", Fecha, MotivoId = inactivo })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "JustificacionTardia", Fecha, MotivoId = 999999 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "JustificacionAusencia", Fecha, MotivoId = soloAusencia })).StatusCode);
    }

    [Fact]
    public async Task Mis_solicitudes_traen_el_nombre_del_motivo_aunque_luego_se_desactive()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-mn");
        var persona = await Persona(d, inst, "mn");
        var motivo = await Motivo(d, inst, "Diligencia institucional", "JustificacionAusencia");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-mn.test", persona, ("asistencia", "marcar")), inst);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/me/asistencia/solicitudes",
            new { Tipo = "JustificacionAusencia", Fecha, MotivoId = motivo })).StatusCode);
        await using (var db = d.Admin())
        {
            await db.MotivosAsistencia.Where(x => x.Id == motivo).ExecuteUpdateAsync(u => u.SetProperty(x => x.Activo, false));
        }

        var s = Assert.Single((await (await c.GetAsync("/me/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudMotivoDto>>())!);
        Assert.Equal(motivo, s.MotivoId);
        Assert.Equal("Diligencia institucional", s.MotivoNombre);
    }

    [Fact]
    public async Task Motivos_para_el_funcionario_lista_solo_los_activos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-ml");
        var persona = await Persona(d, inst, "ml");
        await Motivo(d, inst, "Activo", "JustificacionTardia");
        await Motivo(d, inst, "Inactivo", "JustificacionTardia", activo: false);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@mia-ml.test", persona, ("asistencia", "marcar")), inst);

        var lista = (await (await c.GetAsync("/me/asistencia/motivos")).Content.ReadFromJsonAsync<List<MotivoDto>>())!;
        Assert.Equal("Activo", Assert.Single(lista).Nombre);
    }

    private record MotivoDto(long Id, string Nombre, List<string> AplicaA);
    private record AdjuntoDto(long Id, string Nombre, string? EntidadTipo, long? EntidadId);

    private static MultipartFormDataContent Archivo(string nombre = "constancia.pdf")
    {
        var f = new MultipartFormDataContent();
        var c = new ByteArrayContent([1, 2, 3, 4]);
        c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        f.Add(c, "archivo", nombre);
        return f;
    }

    [Fact]
    public async Task Adjunto_queda_ligado_a_la_solicitud_por_entidad_y_solo_su_dueno_lo_agrega()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-adj");
        var pa = await Persona(d, inst, "adj-a");
        var pb = await Persona(d, inst, "adj-b");
        var ca = d.Cliente(await d.UsuarioPoblacion(inst, "a@mia-adj.test", pa, ("asistencia", "marcar")), inst);
        var cb = d.Cliente(await d.UsuarioPoblacion(inst, "b@mia-adj.test", pb, ("asistencia", "marcar")), inst);
        var s = (await (await ca.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion())).Content.ReadFromJsonAsync<SolicitudDto>())!;

        // Ajena: 404 (no se revela la existencia).
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PostAsync($"/me/asistencia/solicitudes/{s.Id}/adjuntos", Archivo())).StatusCode);

        var r = await ca.PostAsync($"/me/asistencia/solicitudes/{s.Id}/adjuntos", Archivo());
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var doc = (await r.Content.ReadFromJsonAsync<AdjuntoDto>())!;
        Assert.Equal("solicitudasistencia", doc.EntidadTipo);
        Assert.Equal(s.Id, doc.EntidadId);

        var lista = (await (await ca.GetAsync($"/me/asistencia/solicitudes/{s.Id}/adjuntos")).Content.ReadFromJsonAsync<List<AdjuntoDto>>())!;
        Assert.Equal(doc.Id, Assert.Single(lista).Id);

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var enBd = await db.Documentos.AsNoTracking().SingleAsync(x => x.Id == doc.Id);
        Assert.Equal(pa, enBd.PersonaId);
        Assert.Equal("solicitudasistencia", enBd.EntidadTipo);
        Assert.Equal(s.Id, enBd.EntidadId);

        // Extension no permitida.
        Assert.Equal(HttpStatusCode.BadRequest, (await ca.PostAsync($"/me/asistencia/solicitudes/{s.Id}/adjuntos", Archivo("virus.exe"))).StatusCode);
    }

    [Fact]
    public async Task Funcionario_lista_solo_sus_solicitudes()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-lista");
        var pa = await Persona(d, inst, "lista-a");
        var pb = await Persona(d, inst, "lista-b");
        var ca = d.Cliente(await d.UsuarioPoblacion(inst, "a@mia-lista.test", pa, ("asistencia", "marcar")), inst);
        var cb = d.Cliente(await d.UsuarioPoblacion(inst, "b@mia-lista.test", pb, ("asistencia", "marcar")), inst);
        await ca.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion("de A"));
        await cb.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion("de B"));

        var lista = (await (await ca.GetAsync("/me/asistencia/solicitudes")).Content.ReadFromJsonAsync<List<SolicitudDto>>())!;
        var s = Assert.Single(lista);
        Assert.Equal("de A", s.Motivo);
        Assert.Equal(pa, s.PersonaId);
    }

    [Fact]
    public async Task Funcionario_cancela_su_solicitud()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-cancela");
        var pa = await Persona(d, inst, "cancela-a");
        var pb = await Persona(d, inst, "cancela-b");
        var ca = d.Cliente(await d.UsuarioPoblacion(inst, "a@mia-cancela.test", pa, ("asistencia", "marcar")), inst);
        var cb = d.Cliente(await d.UsuarioPoblacion(inst, "b@mia-cancela.test", pb, ("asistencia", "marcar")), inst);
        var s = (await (await ca.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion())).Content.ReadFromJsonAsync<SolicitudDto>())!;

        // Ajena: 404 y sigue Solicitada.
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PostAsync($"/me/asistencia/solicitudes/{s.Id}/cancelar", null)).StatusCode);

        var r = await ca.PostAsync($"/me/asistencia/solicitudes/{s.Id}/cancelar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Cancelada", (await r.Content.ReadFromJsonAsync<SolicitudDto>())!.Estado);

        // Ya no esta Solicitada: no se cancela de nuevo.
        Assert.Equal(HttpStatusCode.Conflict, (await ca.PostAsync($"/me/asistencia/solicitudes/{s.Id}/cancelar", null)).StatusCode);

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var g = await new SolicitudAsistenciaRepositorio(db).ObtenerAsync(inst, s.Id);
        Assert.Equal(EstadoSolicitudAsistencia.Cancelada, g!.Estado);
    }

    [Fact]
    public async Task Crear_solicitud_notifica_a_quien_resuelve()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mia-notif");
        var jefe = await Persona(d, inst, "notif-jefe");
        long unidad;
        await using (var db = d.Admin())
        {
            var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-N", Nombre = "Unidad", JefaturaPersonaId = jefe, Activo = true };
            db.Unidades.Add(u);
            await db.SaveChangesAsync();
            unidad = u.Id;
        }
        var persona = await Persona(d, inst, "notif-yo", unidad);
        var usuarioJefe = await d.UsuarioPoblacion(inst, "jefe@mia-notif.test", jefe);
        var usuarioYo = await d.UsuarioPoblacion(inst, "yo@mia-notif.test", persona, ("asistencia", "marcar"));
        var c = d.Cliente(usuarioYo, inst);

        var s = (await (await c.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion())).Content.ReadFromJsonAsync<SolicitudDto>())!;

        // La alta queda en bitacora y el generador de eventos (mismo camino de los avisos de permisos) avisa a la jefatura.
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
                new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
            await gen.GenerarEventosAsync(inst, DateTimeOffset.UtcNow);
        }
        await using var lectura = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var n = await lectura.Notificaciones.AsNoTracking().Where(x => x.Tipo == "solicitud_asistencia_creada").ToListAsync();
        var notif = Assert.Single(n);
        Assert.Equal(usuarioJefe, notif.UsuarioId);
        Assert.Equal(s.Id.ToString(), notif.EntidadId);
        Assert.DoesNotContain(n, x => x.UsuarioId == usuarioYo);
    }

    [Fact]
    public async Task Sin_token_da_401()
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/me/asistencia?desde=2027-03-01&hasta=2027-03-02")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/me/asistencia/solicitudes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/me/asistencia/solicitudes", Correccion())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/me/asistencia/solicitudes/1/cancelar", null)).StatusCode);
    }
}
