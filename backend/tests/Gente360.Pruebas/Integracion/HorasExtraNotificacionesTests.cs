using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Horas extra enchufadas (aditivo) al pipeline de notificaciones del Inc 12: el aprobador del nivel actual entra
/// al DIGEST (conteo) y el PROPONENTE recibe el evento al resolverse (aprobada/rechazada).
/// </summary>
public class HorasExtraNotificacionesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 2);
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private async Task<int> GenerarDigest(long inst)
    {
        await using var db = App(inst);
        var gen = new GeneradorDigest(db,
            new NotificacionRepositorio(db), new EntregaRepositorio(db), new CursorNotificacionRepositorio(db));
        return await gen.GenerarDigestAsync(inst, Hoy, Ahora);
    }

    private async Task<int> GenerarEventos(long inst)
    {
        await using var db = App(inst);
        var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
        return await gen.GenerarEventosAsync(inst, Ahora);
    }

    private static async Task<IReadOnlyList<Notificacion>> Notificaciones(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
    }

    private static async Task<long> Persona(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula,
            NumeroIdentificacion = "ID-" + Guid.NewGuid().ToString("N")[..10],
            Nombre = "Nombre", PrimerApellido = "Apellido", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Solicitud HE con dos pasos (1 y 2); el nivel actual es <paramref name="nivel"/>.</summary>
    private static async Task<long> SolicitudHE(DatosTenant d, long inst, long persona, long proponente,
        long aprobN1, long aprobN2, EstadoSolicitudHoraExtra estado, int nivel)
    {
        await using var db = d.Admin();
        var s = new SolicitudHoraExtra
        {
            InstitucionId = inst, PersonaId = persona, ProponentePersonaId = proponente, Justificacion = "Cierre",
            Estado = estado, NivelActual = nivel, TotalHoras = 2, CostoEstimadoTotal = 1000,
            SalarioBaseSnapshot = 500000, DivisorSnapshot = 240, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesHoraExtra.Add(s);
        await db.SaveChangesAsync();
        db.AprobacionesHoraExtra.AddRange(
            new AprobacionHoraExtra { InstitucionId = inst, SolicitudId = s.Id, Orden = 1, AprobadorPersonaId = aprobN1,
                Estado = nivel > 1 ? EstadoPasoAprobacionHE.Aprobado : EstadoPasoAprobacionHE.Pendiente },
            new AprobacionHoraExtra { InstitucionId = inst, SolicitudId = s.Id, Orden = 2, AprobadorPersonaId = aprobN2,
                Estado = EstadoPasoAprobacionHE.Pendiente });
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task Bitacora(DatosTenant d, long inst, long? actor, string accion, long entidadId)
    {
        await using var db = d.Admin();
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, UsuarioId = actor, Accion = accion, Entidad = "solicitudhoraextra",
            EntidadId = entidadId.ToString(), Fecha = Ahora,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Digest_cuenta_la_solicitud_HE_del_aprobador_del_nivel_actual_y_no_el_del_otro_nivel()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("he-dig");
        var persona = await Persona(d, inst);
        var proponente = await Persona(d, inst);
        var a1 = await Persona(d, inst);
        var a2 = await Persona(d, inst);
        var u1 = await d.UsuarioPoblacion(inst, "a1@he-dig.test", a1);
        await d.UsuarioPoblacion(inst, "a2@he-dig.test", a2);
        await SolicitudHE(d, inst, persona, proponente, a1, a2, EstadoSolicitudHoraExtra.EnAprobacion, 1);

        Assert.Equal(1, await GenerarDigest(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal("pendiente_digest", n.Tipo);
        Assert.Equal(u1, n.UsuarioId);
        Assert.Contains("1 de horas extra", n.Cuerpo);
    }

    [Fact]
    public async Task Digest_tras_avanzar_de_nivel_avisa_al_aprobador_del_nuevo_nivel()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("he-dig2");
        var persona = await Persona(d, inst);
        var proponente = await Persona(d, inst);
        var a1 = await Persona(d, inst);
        var a2 = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "a1@he-dig2.test", a1);
        var u2 = await d.UsuarioPoblacion(inst, "a2@he-dig2.test", a2);
        await SolicitudHE(d, inst, persona, proponente, a1, a2, EstadoSolicitudHoraExtra.EnAprobacion, 2);

        Assert.Equal(1, await GenerarDigest(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(u2, n.UsuarioId);
    }

    [Fact]
    public async Task Digest_ignora_solicitudes_HE_ya_resueltas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("he-dig3");
        var persona = await Persona(d, inst);
        var proponente = await Persona(d, inst);
        var a1 = await Persona(d, inst);
        var a2 = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "a1@he-dig3.test", a1);
        await SolicitudHE(d, inst, persona, proponente, a1, a2, EstadoSolicitudHoraExtra.Aprobada, 1);

        Assert.Equal(0, await GenerarDigest(inst));
    }

    [Theory]
    [InlineData("solicitud_hora_extra_aprobada", "aprobada")]
    [InlineData("solicitud_hora_extra_rechazada", "rechazada")]
    public async Task Al_resolverse_el_PROPONENTE_recibe_el_evento_no_el_aprobador_ni_el_funcionario(string accion, string palabra)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("he-ev-" + palabra);
        var persona = await Persona(d, inst);
        var proponente = await Persona(d, inst);
        var a1 = await Persona(d, inst);
        var uPersona = await d.UsuarioPoblacion(inst, "p@he-ev-" + palabra + ".test", persona);
        var uProp = await d.UsuarioPoblacion(inst, "j@he-ev-" + palabra + ".test", proponente);
        var uA1 = await d.UsuarioPoblacion(inst, "a@he-ev-" + palabra + ".test", a1);
        var estado = palabra == "aprobada" ? EstadoSolicitudHoraExtra.Aprobada : EstadoSolicitudHoraExtra.Rechazada;
        var sol = await SolicitudHE(d, inst, persona, proponente, a1, a1, estado, 1);
        await Bitacora(d, inst, uA1, accion, sol);

        Assert.Equal(1, await GenerarEventos(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal("solicitud_hora_extra_resuelta", n.Tipo);
        Assert.Equal(uProp, n.UsuarioId);
        Assert.NotEqual(uA1, n.UsuarioId);
        Assert.NotEqual(uPersona, n.UsuarioId);
        Assert.Equal("solicitudhoraextra", n.EntidadTipo);
        Assert.Equal(sol.ToString(), n.EntidadId);
        Assert.Contains(palabra, n.Titulo.ToLowerInvariant());
        Assert.Equal(palabra == "rechazada" ? SeveridadNotificacion.Aviso : SeveridadNotificacion.Info, n.Severidad);
    }

    [Theory]
    [InlineData("solicitud_hora_extra_alta")]
    [InlineData("solicitud_hora_extra_nivel_aprobado")]
    [InlineData("solicitud_hora_extra_cancelada")]
    public async Task Alta_nivel_y_cancelacion_no_generan_evento_inmediato(string accion)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("he-sin-" + accion[^6..]);
        var persona = await Persona(d, inst);
        var proponente = await Persona(d, inst);
        var a1 = await Persona(d, inst);
        await d.UsuarioPoblacion(inst, "j@he-sin.test", proponente);
        await d.UsuarioPoblacion(inst, "a@he-sin.test", a1);
        var sol = await SolicitudHE(d, inst, persona, proponente, a1, a1, EstadoSolicitudHoraExtra.EnAprobacion, 1);
        await Bitacora(d, inst, null, accion, sol);

        Assert.Equal(0, await GenerarEventos(inst));
        Assert.Empty(await Notificaciones(d, inst));
    }
}
