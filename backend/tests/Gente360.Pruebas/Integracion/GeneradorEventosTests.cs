using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Generador de eventos desde la bitacora: mapea un conjunto curado de acciones a notificaciones idempotentes,
/// resolviendo el DESTINATARIO (solicitante, persona de la entidad, jefatura) y NUNCA el actor (aprobador).
/// Ejercido con el rol de la app (RLS real) + reloj falso.
/// </summary>
public class GeneradorEventosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private static GeneradorEventos Generador(Gente360DbContext db) =>
        new(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));

    private async Task<int> Generar(long inst)
    {
        await using var db = App(inst);
        return await Generador(db).GenerarEventosAsync(inst, Ahora);
    }

    private static async Task<IReadOnlyList<Notificacion>> Notificaciones(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
    }

    // --- Siembra de apoyo (contexto admin, sin RLS) ---

    private static async Task<long> Persona(DatosTenant d, long inst, long? unidadId = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst,
            TipoIdentificacion = TipoIdentificacion.Cedula,
            NumeroIdentificacion = "ID-" + Guid.NewGuid().ToString("N")[..10],
            Nombre = "Nombre",
            PrimerApellido = "Apellido",
            Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
            UnidadId = unidadId,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> CrearUnidad(DatosTenant d, long inst, long jefaturaPersonaId)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad
        {
            InstitucionId = inst, Codigo = "U-" + Guid.NewGuid().ToString("N")[..8], Nombre = "Unidad",
            JefaturaPersonaId = jefaturaPersonaId, Activo = true,
        };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> SolicitudVacaciones(DatosTenant d, long inst, long personaId, long solicitadoPor)
    {
        await using var db = d.Admin();
        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = new DateOnly(2026, 1, 5),
            FechaHasta = new DateOnly(2026, 1, 9), DiasHabiles = 5, Estado = EstadoSolicitud.Aprobada,
            SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesVacaciones.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task<long> SolicitudAccion(DatosTenant d, long inst, long personaId, long? unidadId, long solicitadoPor)
    {
        await using var db = d.Admin();
        var ta = new TipoAprobacion { InstitucionId = inst, Nombre = "TA", Activo = true };
        db.TiposAprobacion.Add(ta);
        await db.SaveChangesAsync();
        var tap = new TipoAccionPersonal
        {
            InstitucionId = inst, Nombre = "Traslado", Codigo = "C-" + Guid.NewGuid().ToString("N")[..8],
            Clase = ClaseMovimiento.Traslado, TipoAprobacionId = ta.Id, Activo = true,
        };
        db.TiposAccionPersonal.Add(tap);
        await db.SaveChangesAsync();
        var s = new SolicitudAccionPersonal
        {
            InstitucionId = inst, PersonaId = personaId, TipoAccionPersonalId = tap.Id, Puesto = "P",
            Clase = "Clase", Jornada = "Tiempo completo", Condicion = Condicion.Propiedad,
            FechaEfectiva = new DateOnly(2026, 2, 1), UnidadId = unidadId, Estado = EstadoSolicitudAccion.Aprobada,
            NivelActual = 1, SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesAccionPersonal.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task<long> Certificacion(DatosTenant d, long inst, long personaId)
    {
        await using var db = d.Admin();
        var x = new Certificacion
        {
            InstitucionId = inst, PersonaId = personaId, Nombre = "Cert", EntidadEmisora = "ISC2",
            EstadoVerificacion = EstadoVerificacion.EnRevision, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Certificaciones.Add(x);
        await db.SaveChangesAsync();
        return x.Id; // la bitacora del modulo registra la entidad como el nombre del subtipo en minusculas: "certificacion"
    }

    private static async Task<long> FilaBitacora(DatosTenant d, long inst, long? actorUsuarioId, string accion, string entidad, long entidadId)
    {
        await using var db = d.Admin();
        var b = new Bitacora
        {
            InstitucionId = inst, UsuarioId = actorUsuarioId, Accion = accion, Entidad = entidad,
            EntidadId = entidadId.ToString(), Fecha = Ahora,
        };
        db.Bitacora.Add(b);
        await db.SaveChangesAsync();
        return b.Id;
    }

    [Fact]
    public async Task Vacaciones_aprobada_notifica_al_SOLICITANTE_no_al_aprobador()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-sol");
        var solicitante = await Persona(d, inst);
        var aprobadorP = await Persona(d, inst);
        var uSolicitante = await d.UsuarioPoblacion(inst, "sol@ge-sol.test", solicitante);
        var uAprobador = await d.UsuarioPoblacion(inst, "jefe@ge-sol.test", aprobadorP);
        var sol = await SolicitudVacaciones(d, inst, solicitante, uSolicitante);
        await FilaBitacora(d, inst, uAprobador, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sol);

        var creadas = await Generar(inst);

        Assert.Equal(1, creadas);
        var notis = await Notificaciones(d, inst);
        var n = Assert.Single(notis);
        Assert.Equal(uSolicitante, n.UsuarioId);
        Assert.NotEqual(uAprobador, n.UsuarioId);
        Assert.Equal("solicitud_vacaciones_resuelta", n.Tipo);
        Assert.Equal(SeveridadNotificacion.Info, n.Severidad);
        Assert.Equal("solicitudvacaciones", n.EntidadTipo);
        Assert.Equal(sol.ToString(), n.EntidadId);
    }

    [Fact]
    public async Task Escala_enviada_avisa_a_quien_revisa_y_no_a_quien_la_envio()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-esc");
        var envia = await d.UsuarioPlanilla(inst, "envia@ge-esc.test", "ver", "configurar", "revisar");
        var revisa = await d.UsuarioPlanilla(inst, "revisa@ge-esc.test", "ver", "revisar");
        var soloVer = await d.UsuarioPlanilla(inst, "ver@ge-esc.test", "ver");
        await using (var db = d.Admin())
        {
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = inst, UsuarioId = envia, Accion = "escala_salarial_enviada", Entidad = "escala_salarial",
                EntidadId = "7", ValorAnterior = "{\"escalaId\":7,\"numero\":3}", Fecha = Ahora,
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(revisa, n.UsuarioId);
        Assert.NotEqual(soloVer, n.UsuarioId);
        Assert.Equal("planilla_escala_por_aprobar", n.Tipo);
        Assert.Equal("Escala lista para aprobaci\u00f3n", n.Titulo);
        Assert.Equal("La escala n\u00famero 3 est\u00e1 lista para aprobar.", n.Cuerpo);
        Assert.Equal("/planillas/escalas", n.Ruta);
    }

    [Fact]
    public async Task Acciones_de_escala_generadas_avisan_a_quien_calcula_sin_montos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-acc-esc");
        var calcula = await d.UsuarioPlanilla(inst, "calc@ge-acc-esc.test", "ver", "calcular");
        var revisa = await d.UsuarioPlanilla(inst, "revisa@ge-acc-esc.test", "ver", "revisar");
        await using (var db = d.Admin())
        {
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = inst, UsuarioId = revisa, Accion = "escala_acciones_generadas", Entidad = "escala_salarial",
                EntidadId = "9", ValorAnterior = "{\"escalaId\":9,\"numero\":2,\"cantidad\":4}", Fecha = Ahora,
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(calcula, n.UsuarioId);
        Assert.Equal("acciones_pendientes_enviar_firmar", n.Tipo);
        Assert.Equal(SeveridadNotificacion.Aviso, n.Severidad);
        Assert.Equal("Acciones de personal pendientes de enviar a firmar", n.Titulo);
        Assert.Equal("Se generaron 4 acciones de personal de la escala n\u00famero 2; est\u00e1n pendientes de enviar a firmar.", n.Cuerpo);
        Assert.Equal("/acciones-personal/seguimiento", n.Ruta);
    }

    [Fact]
    public async Task Salario_revertido_avisa_a_quien_ve_planilla_sin_montos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-sal-rev");
        var ve = await d.UsuarioPlanilla(inst, "ve@ge-sal-rev.test", "ver");
        var actor = await d.UsuarioPlanilla(inst, "actor@ge-sal-rev.test", "calcular");
        await using (var db = d.Admin())
        {
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = inst, UsuarioId = actor, Accion = "accion_personal_salario_revertido", Entidad = "solicitudaccionpersonal",
                EntidadId = "41", ValorNuevo = "{\"salarioReconocidoId\":5,\"codigo\":\"cambio_categoria_en_o_antes_de_rige\"}", Fecha = Ahora,
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(ve, n.UsuarioId);
        Assert.Equal("accion_personal_salario_revertido", n.Tipo);
        Assert.Equal(SeveridadNotificacion.Aviso, n.Severidad);
        Assert.Equal("Aumento por escala revertido", n.Titulo);
        Assert.DoesNotMatch("[0-9]", n.Cuerpo);
        Assert.Equal("/acciones-personal/41", n.Ruta);
    }

    [Fact]
    public async Task Segunda_corrida_no_duplica_nada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-idem");
        var persona = await Persona(d, inst);
        var u = await d.UsuarioPoblacion(inst, "u@ge-idem.test", persona);
        var sol = await SolicitudVacaciones(d, inst, persona, u);
        await FilaBitacora(d, inst, u, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sol);

        Assert.Equal(1, await Generar(inst));
        Assert.Equal(0, await Generar(inst));
        Assert.Single(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task Accion_fuera_del_catalogo_no_genera_nada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-fuera");
        await FilaBitacora(d, inst, null, "login", "sesion", 1);

        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task Accion_personal_aplicada_genera_resuelta_y_nombramiento_nuevo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-ap");
        var jefe = await Persona(d, inst);
        var unidad = await CrearUnidad(d, inst, jefe);
        var afectada = await Persona(d, inst, unidad);
        var uAfectada = await d.UsuarioPoblacion(inst, "afectada@ge-ap.test", afectada);
        var uJefe = await d.UsuarioPoblacion(inst, "jefe@ge-ap.test", jefe);
        var uActor = await d.UsuarioPoblacion(inst, "actor@ge-ap.test", await Persona(d, inst));
        var sol = await SolicitudAccion(d, inst, afectada, unidad, uActor);
        await FilaBitacora(d, inst, uActor, "accion_personal_aplicada", "solicitudaccionpersonal", sol);

        var creadas = await Generar(inst);

        var notis = await Notificaciones(d, inst);
        // afectada: accion_personal_resuelta (Sol+Persona dedup) + nombramiento_nuevo (Persona). jefe: nombramiento_nuevo.
        Assert.Equal(3, creadas);
        Assert.Contains(notis, n => n.UsuarioId == uAfectada && n.Tipo == "accion_personal_resuelta");
        Assert.Contains(notis, n => n.UsuarioId == uAfectada && n.Tipo == "nombramiento_nuevo");
        Assert.Contains(notis, n => n.UsuarioId == uJefe && n.Tipo == "nombramiento_nuevo");
        Assert.DoesNotContain(notis, n => n.UsuarioId == uActor);
    }

    [Fact]
    public async Task AprobadoresDeLaCadena_resuelve_a_TODOS_los_pasos_y_no_a_otros()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-cadena");
        var afectada = await Persona(d, inst);
        var ap1 = await Persona(d, inst);
        var ap2 = await Persona(d, inst);
        var uAp1 = await d.UsuarioPoblacion(inst, "ap1@ge-cadena.test", ap1);
        var uAp2 = await d.UsuarioPoblacion(inst, "ap2@ge-cadena.test", ap2);
        var uOtro = await d.UsuarioPoblacion(inst, "otro@ge-cadena.test", await Persona(d, inst));
        var sol = await SolicitudAccion(d, inst, afectada, null, uOtro);
        await using (var adm = d.Admin())
        {
            adm.AprobacionesAccion.AddRange(
                new AprobacionAccion { InstitucionId = inst, SolicitudId = sol, Orden = 1, AprobadorPersonaId = ap1, Estado = EstadoPasoAprobacion.Pendiente },
                new AprobacionAccion { InstitucionId = inst, SolicitudId = sol, Orden = 2, AprobadorPersonaId = ap2, Estado = EstadoPasoAprobacion.Pendiente });
            await adm.SaveChangesAsync();
        }

        await using var db = App(inst);
        var r = await new ResolutorDestinatarios(db).ResolverAsync(
            inst, new ReglaDestino.AprobadoresDeLaCadena(), "solicitudaccionpersonal", sol.ToString());

        Assert.Equal(new[] { uAp1, uAp2 }.OrderBy(x => x), r.OrderBy(x => x));
        Assert.DoesNotContain(uOtro, r);
        Assert.Empty(await new ResolutorDestinatarios(db).ResolverAsync(
            inst, new ReglaDestino.AprobadoresDeLaCadena(), "solicitudvacaciones", sol.ToString()));
    }

    [Fact]
    public async Task Persona_sin_usuario_ligado_no_aporta_destinatarios_ni_lanza()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-sinusr");
        var persona = await Persona(d, inst); // sin usuario ligado
        var sol = await SolicitudVacaciones(d, inst, persona, 0);
        await FilaBitacora(d, inst, null, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sol);

        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notificaciones(d, inst));
    }

    [Fact]
    public async Task Persona_con_dos_usuarios_genera_dos_notificaciones()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-dos");
        var persona = await Persona(d, inst);
        var u1 = await d.UsuarioPoblacion(inst, "u1@ge-dos.test", persona);
        var u2 = await d.UsuarioPoblacion(inst, "u2@ge-dos.test", persona);
        var sol = await SolicitudVacaciones(d, inst, persona, u1);
        await FilaBitacora(d, inst, u1, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sol);

        Assert.Equal(2, await Generar(inst));
        var notis = await Notificaciones(d, inst);
        Assert.Equal(2, notis.Count);
        Assert.Contains(notis, n => n.UsuarioId == u1);
        Assert.Contains(notis, n => n.UsuarioId == u2);
    }

    [Fact]
    public async Task Evento_de_rechazo_eleva_la_severidad_a_Aviso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-rech");
        var persona = await Persona(d, inst);
        var u = await d.UsuarioPoblacion(inst, "u@ge-rech.test", persona);
        var sol = await SolicitudVacaciones(d, inst, persona, u);
        await FilaBitacora(d, inst, u, "vacaciones_solicitud_rechazada", "solicitudvacaciones", sol);

        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(SeveridadNotificacion.Aviso, n.Severidad);
        Assert.Equal("solicitud_vacaciones_resuelta", n.Tipo);
    }

    [Fact]
    public async Task Atestado_verificado_notifica_al_DUENNO_no_al_revisor_y_el_alta_no_genera_nada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ge-atest");
        var duenno = await Persona(d, inst);
        var uDuenno = await d.UsuarioPoblacion(inst, "duenno@ge-atest.test", duenno);
        var uRevisor = await d.UsuarioPoblacion(inst, "revisor@ge-atest.test", await Persona(d, inst));
        var cert = await Certificacion(d, inst, duenno);

        // El ALTA no debe notificar (seria ruido para el duenno; no es el evento que le interesa).
        await FilaBitacora(d, inst, uDuenno, "atestado_alta", "certificacion", cert);
        Assert.Equal(0, await Generar(inst));
        Assert.Empty(await Notificaciones(d, inst));

        // La RESOLUCION (verificado) si notifica, y va al DUENNO del atestado, nunca al revisor que actuo en la bitacora.
        await FilaBitacora(d, inst, uRevisor, "atestado_verificado", "certificacion", cert);
        Assert.Equal(1, await Generar(inst));
        var n = Assert.Single(await Notificaciones(d, inst));
        Assert.Equal(uDuenno, n.UsuarioId);
        Assert.NotEqual(uRevisor, n.UsuarioId);
        Assert.Equal("atestado_resuelto", n.Tipo);
        Assert.Equal(SeveridadNotificacion.Info, n.Severidad); // verificado = Info (un rechazo/subsanacion elevaria a Aviso)
        Assert.Equal("certificacion", n.EntidadTipo);
        Assert.Equal(cert.ToString(), n.EntidadId);
    }

    [Fact]
    public async Task No_cruza_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("ge-aisla-a");
        var b = await d.Institucion("ge-aisla-b");
        var persona = await Persona(d, a);
        var u = await d.UsuarioPoblacion(a, "u@ge-aisla-a.test", persona);
        var sol = await SolicitudVacaciones(d, a, persona, u);
        await FilaBitacora(d, a, u, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sol);

        Assert.Equal(0, await Generar(b)); // B no ve la bitacora de A
        Assert.Empty(await Notificaciones(d, b));
        Assert.Equal(1, await Generar(a)); // A si
        Assert.Single(await Notificaciones(d, a));
    }
}
