using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 18: devolucion de solicitudes con detalle y plazo (HU-CAR-14) y reenvio que conserva (o no) el recibo original.</summary>
public class DevolucionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Devolver(string? Motivo, int? PlazoDias);
    private record DevueltaDto(long Id, string Estado, DateOnly Plazo);
    private record ReenviadaDto(long Id, string Estado, DateTimeOffset FechaRecibo, bool ReciboConservado);

    private sealed record Mundo(DatosTenant D, long Inst, long PersonaId, long SolicitudId, DateTimeOffset ReciboOriginal, long UsuarioSolicitante);

    private async Task<Mundo> Armar(string sufijo, bool conservar = true, EstadoSolicitud estado = EstadoSolicitud.Recibida)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dev-" + sufijo);
        long persona, sol;
        var recibo = new DateTimeOffset(2026, 6, 10, 14, 0, 0, TimeSpan.Zero);
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "dev-" + sufijo, Nombre = "N", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
            db.ParametrosCarrera.Add(new ParametrosCarrera { InstitucionId = inst, ConservarReciboEnDevolucion = conservar });
            var s = new SolicitudCarrera { InstitucionId = inst, PersonaId = persona, Tipo = TipoSolicitud.Ajuste, FechaRecibo = recibo, Estado = estado };
            db.Solicitudes.Add(s);
            await db.SaveChangesAsync();
            sol = s.Id;
        }
        var uSol = await d.UsuarioPoblacion(inst, $"s{sufijo}@dev.test", persona);
        return new Mundo(d, inst, persona, sol, recibo, uSol);
    }

    private static async Task<HttpClient> Gestor(Mundo m) =>
        m.D.Cliente(await m.D.Usuario(m.Inst, $"g{Guid.NewGuid():N}@dev.test", false, ("personas", "ver"), ("carrera", "gestionar")), m.Inst);

    private HttpClient Solicitante(Mundo m) => m.D.Cliente(m.UsuarioSolicitante, m.Inst);

    private async Task Generar(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
        await gen.GenerarEventosAsync(inst, DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Devolver_envia_detalle_y_plazo_por_correo_y_app()
    {
        var m = await Armar("notif");
        var r = await (await Gestor(m)).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("Falta el titulo de bachillerato", 5));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<DevueltaDto>())!;
        Assert.Equal("Devuelta", dto.Estado);
        var plazoEsperado = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)).AddDays(5);
        Assert.InRange(dto.Plazo.DayNumber, plazoEsperado.DayNumber - 1, plazoEsperado.DayNumber + 1);

        await Generar(m.Inst);

        await using var db = m.D.Admin();
        var s = await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId);
        Assert.Equal(EstadoSolicitud.Devuelta, s.Estado);
        Assert.Equal("Falta el titulo de bachillerato", s.MotivoDevolucion);
        Assert.Equal(dto.Plazo, s.PlazoDevolucion);

        // App: notificacion al solicitante con detalle y plazo.
        var n = Assert.Single(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.Tipo == "carrera_solicitud_devuelta").ToListAsync());
        Assert.Equal(m.UsuarioSolicitante, n.UsuarioId);
        Assert.Contains("Falta el titulo de bachillerato", n.Cuerpo);
        Assert.Contains(dto.Plazo.ToString("dd/MM/yyyy"), n.Cuerpo);
        // Correo: entrega encolada por el canal Correo.
        var entregas = await db.EntregasNotificacion.AsNoTracking().Where(e => e.NotificacionId == n.Id).ToListAsync();
        Assert.Contains(entregas, e => e.Canal == CanalEntrega.Correo);
    }

    [Fact]
    public async Task Devolver_sin_motivo_se_rechaza_sin_cambiar_estado_ni_notificar()
    {
        var m = await Armar("vacio");
        var g = await Gestor(m);
        foreach (var motivo in new string?[] { null, "", "   " })
            Assert.Equal(HttpStatusCode.BadRequest, (await g.PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver(motivo, 5))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await g.PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("x", 0))).StatusCode);

        await Generar(m.Inst);
        await using var db = m.D.Admin();
        Assert.Equal(EstadoSolicitud.Recibida, (await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId)).Estado);
        Assert.Empty(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync());
    }

    [Fact]
    public async Task Devolver_requiere_permiso_y_estado_valido()
    {
        var m = await Armar("perm");
        var sinPermiso = m.D.Cliente(await m.D.Usuario(m.Inst, $"x{Guid.NewGuid():N}@dev.test", false, ("personas", "ver")), m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("m", 5))).StatusCode);

        var resuelta = await Armar("resuelta", estado: EstadoSolicitud.Resuelta);
        Assert.Equal(HttpStatusCode.Conflict, (await (await Gestor(resuelta)).PostAsJsonAsync($"/carrera/solicitudes/{resuelta.SolicitudId}/devolver", new Devolver("m", 5))).StatusCode);
    }

    [Fact]
    public async Task Respuesta_dentro_de_plazo_conserva_fecha_recibo_original_si_config()
    {
        var m = await Armar("conserva", conservar: true);
        await (await Gestor(m)).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("Falta documento", 10));

        var r = await Solicitante(m).PostAsync($"/carrera/solicitudes/{m.SolicitudId}/reenviar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<ReenviadaDto>())!;
        Assert.Equal("Recibida", dto.Estado);
        Assert.True(dto.ReciboConservado);

        await using var db = m.D.Admin();
        var s = await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId);
        Assert.Equal(EstadoSolicitud.Recibida, s.Estado);
        Assert.Equal(m.ReciboOriginal, s.FechaRecibo);
        Assert.Null(s.PlazoDevolucion);
    }

    [Fact]
    public async Task Respuesta_dentro_de_plazo_reinicia_fecha_recibo_si_la_config_no_lo_permite()
    {
        var m = await Armar("reinicia", conservar: false);
        await (await Gestor(m)).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("Falta documento", 10));

        var dto = (await (await Solicitante(m).PostAsync($"/carrera/solicitudes/{m.SolicitudId}/reenviar", null)).Content.ReadFromJsonAsync<ReenviadaDto>())!;
        Assert.False(dto.ReciboConservado);

        await using var db = m.D.Admin();
        var s = await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId);
        Assert.True(s.FechaRecibo > m.ReciboOriginal);
        Assert.Equal(EstadoSolicitud.Recibida, s.Estado);
    }

    [Fact]
    public async Task Respuesta_fuera_de_plazo_reinicia_fecha_recibo_aunque_la_config_conserve()
    {
        var m = await Armar("tarde", conservar: true);
        await (await Gestor(m)).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("Falta documento", 5));
        await using (var adm = m.D.Admin())
            await adm.Solicitudes.Where(x => x.Id == m.SolicitudId).ExecuteUpdateAsync(u => u.SetProperty(x => x.PlazoDevolucion, new DateOnly(2026, 1, 1)));

        var dto = (await (await Solicitante(m).PostAsync($"/carrera/solicitudes/{m.SolicitudId}/reenviar", null)).Content.ReadFromJsonAsync<ReenviadaDto>())!;
        Assert.False(dto.ReciboConservado);
        await using var db = m.D.Admin();
        Assert.True((await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId)).FechaRecibo > m.ReciboOriginal);
    }

    [Fact]
    public async Task Reenviar_solo_lo_hace_el_solicitante_y_solo_si_esta_devuelta()
    {
        var m = await Armar("ajeno");
        // No devuelta aun: 409.
        Assert.Equal(HttpStatusCode.Conflict, (await Solicitante(m).PostAsync($"/carrera/solicitudes/{m.SolicitudId}/reenviar", null)).StatusCode);
        await (await Gestor(m)).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/devolver", new Devolver("m", 5));
        // Otro funcionario: 404 (no revela existencia).
        long otraPersona;
        await using (var db = m.D.Admin())
        {
            var p = new Persona { InstitucionId = m.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "dev-otra", Nombre = "O", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            otraPersona = p.Id;
        }
        var otro = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "otro@dev.test", otraPersona), m.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsync($"/carrera/solicitudes/{m.SolicitudId}/reenviar", null)).StatusCode);
    }
}
