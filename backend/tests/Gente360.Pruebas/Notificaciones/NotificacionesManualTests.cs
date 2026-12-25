using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Notificaciones;

/// <summary>Correos/avisos del Manual de Puestos (RQ 08-01 aviso, RQ 08-09): enganchados al generador de eventos de bitacora.</summary>
public class NotificacionesManualTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 16, 30, 0, TimeSpan.Zero);

    private sealed class ResolutorFijo(long? persona) : IResolutorAprobadorManual
    {
        public long? RedactorRecibido;
        public Task<long?> ResolverAsync(long inst, long? redactorPersonaId, DateOnly fecha, CancellationToken ct)
        { RedactorRecibido = redactorPersonaId; return Task.FromResult(persona); }
    }

    private sealed record Mundo(DatosTenant D, long Inst, long Descripcion, long UsuarioRedactor, long UsuarioAprobador, long UsuarioGrupo);

    private static async Task<long> Persona(DatosTenant d, long inst, string id)
    {
        await using var db = d.Admin();
        var p = new Persona { InstitucionId = inst, NumeroIdentificacion = id, Nombre = id, PrimerApellido = "X", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1) };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<(Mundo M, long PersonaAprobadora)> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var pRed = await Persona(d, inst, codigo + "-r");
        var pApr = await Persona(d, inst, codigo + "-a");
        var pGrp = await Persona(d, inst, codigo + "-g");
        var uRed = await d.UsuarioPoblacion(inst, $"r@{codigo}.test", pRed, ("manual-puestos", "gestionar"));
        var uApr = await d.UsuarioPoblacion(inst, $"a@{codigo}.test", pApr, ("manual-puestos", "aprobar"));
        var uGrp = await d.UsuarioPoblacion(inst, $"g@{codigo}.test", pGrp, ("manual-puestos", "aprobar"));
        long desc;
        await using (var db = d.Admin())
        {
            var c = new ClasePuesto { InstitucionId = inst, Codigo = "c", Nombre = "Profesional 1" };
            var g = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = "Lic", TipoCategoria = TipoCategoriaGrado.Profesional };
            db.ClasesPuesto.Add(c); db.CatalogoGradosAcademicos.Add(g);
            await db.SaveChangesAsync();
            var x = new DescripcionPuesto
            {
                InstitucionId = inst, ClasePuestoId = c.Id, Version = 2, Estado = EstadoDescripcionPuesto.Pendiente, CodigoClase = "c", Proposito = "p",
                ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "rt", ActivosEquipoMateriales = "a", IndependenciaFuncional = "if",
                MedioAmbiente = "m", PersonalACargo = "pc", CatalogoGradoAcademicoId = g.Id, CreadoPor = uRed, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.DescripcionesPuesto.Add(x);
            await db.SaveChangesAsync();
            desc = x.Id;
        }
        return (new Mundo(d, inst, desc, uRed, uApr, uGrp), pApr);
    }

    private static async Task Bitacora(Mundo m, string accion, long actor, string? valorAnterior)
    {
        await using var db = m.D.Admin();
        db.Bitacora.Add(new Bitacora { InstitucionId = m.Inst, UsuarioId = actor, Accion = accion, Entidad = "descripcion_puesto",
            EntidadId = m.Descripcion.ToString(), ValorAnterior = valorAnterior, Fecha = Ahora });
        await db.SaveChangesAsync();
    }

    private async Task<int> Generar(long inst, IResolutorAprobadorManual? resolutor)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db, resolutor));
        return await gen.GenerarEventosAsync(inst, Ahora);
    }

    private static async Task<List<Notificacion>> Notis(Mundo m)
    {
        await using var db = m.D.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync();
    }

    [Fact]
    public async Task Nueva_version_notifica_al_aprobador_resuelto_con_el_redactor_como_referencia()
    {
        var (m, pApr) = await Armar("nm-nv");
        var fijo = new ResolutorFijo(pApr);
        await Bitacora(m, "manual_puesto_nueva_version", m.UsuarioRedactor, "clase=c|v1->v2|Pendiente");

        Assert.Equal(1, await Generar(m.Inst, fijo));

        var n = Assert.Single(await Notis(m));
        Assert.Equal(m.UsuarioAprobador, n.UsuarioId);
        Assert.Equal("manual_puesto_nueva_version", n.Tipo);
        Assert.Contains("Profesional 1", n.Titulo + n.Cuerpo);
        Assert.NotNull(fijo.RedactorRecibido); // se resolvio con la persona del redactor (CreadoPor)
        Assert.NotEqual(pApr, fijo.RedactorRecibido);
    }

    [Fact]
    public async Task Nueva_version_sin_aprobador_resoluble_no_genera_nada()
    {
        var (m, _) = await Armar("nm-nv0");
        await Bitacora(m, "manual_puesto_nueva_version", m.UsuarioRedactor, "clase=c|v1->v2|Pendiente");
        Assert.Equal(0, await Generar(m.Inst, new ResolutorFijo(null)));
        Assert.Empty(await Notis(m));
    }

    [Fact]
    public async Task Aprobado_notifica_al_remitente_y_al_grupo_con_asunto_y_fecha_hora_usuario()
    {
        var (m, _) = await Armar("nm-ap");
        await Bitacora(m, "manual_puesto_aprobado", m.UsuarioAprobador, "clase=c|v2|Vigente");

        Assert.Equal(3, await Generar(m.Inst, null)); // redactor + 2 con manual-puestos.aprobar (aprobador y grupo)

        var notis = await Notis(m);
        Assert.Equal(new[] { m.UsuarioRedactor, m.UsuarioAprobador, m.UsuarioGrupo }.Order(), notis.Select(x => x.UsuarioId).Order());
        var n = notis.First();
        Assert.Equal("manual_puesto_aprobado", n.Tipo);
        Assert.Equal("Aprobaci\u00f3n de Manual de Puesto: Profesional 1", n.Titulo);
        Assert.Contains("a@nm-ap.test", n.Cuerpo);        // usuario
        Assert.Contains("02/12/2026", n.Cuerpo);           // fecha en hora de Costa Rica
        Assert.Contains("10:30", n.Cuerpo);                // 16:30 UTC = 10:30 CR
    }

    [Theory]
    [InlineData("manual_puesto_rechazado", "manual_puesto_rechazado", "Rechazado")]
    [InlineData("manual_puesto_devuelto", "manual_puesto_devuelto", "Devuelto")]
    public async Task Rechazado_y_devuelto_llevan_la_justificacion_incluso_con_barras_en_el_texto(string accion, string tipo, string estado)
    {
        var (m, _) = await Armar("nm-" + estado[..3].ToLower());
        await Bitacora(m, accion, m.UsuarioAprobador, $"clase=c|v2|{estado}|Falta detalle | del impacto");

        Assert.Equal(3, await Generar(m.Inst, null));

        var notis = await Notis(m);
        Assert.All(notis, n =>
        {
            Assert.Equal(tipo, n.Tipo);
            Assert.Contains("Falta detalle | del impacto", n.Cuerpo);
            Assert.Contains("Profesional 1", n.Titulo);
        });
        Assert.Contains(notis, n => n.UsuarioId == m.UsuarioRedactor);
    }

    [Theory]
    [InlineData("manual_puesto_aprobado")]
    [InlineData("manual_puesto_rechazado")]
    [InlineData("manual_puesto_devuelto")]
    public async Task Fila_de_bitacora_anomala_sin_detalle_se_salta_sin_lanzar(string accion)
    {
        var (m, _) = await Armar("nm-an-" + accion[14..17]);
        await using (var db = m.D.Admin())
        {
            db.Bitacora.Add(new Bitacora { InstitucionId = m.Inst, UsuarioId = m.UsuarioAprobador, Accion = accion, Entidad = "descripcion_puesto",
                EntidadId = "no-numerico", ValorAnterior = "clase=c|v2|X", Fecha = Ahora });
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await Generar(m.Inst, null));
        Assert.Empty(await Notis(m));
    }

    [Fact]
    public async Task No_regresion_tipo_existente_conserva_titulo_cuerpo_y_destinatario()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nm-reg");
        var p = await Persona(d, inst, "nm-reg-p");
        var u = await d.UsuarioPoblacion(inst, "u@nm-reg.test", p);
        long sol;
        await using (var db = d.Admin())
        {
            var s = new Gente360.Dominio.Vacaciones.SolicitudVacaciones
            {
                InstitucionId = inst, PersonaId = p, FechaDesde = new DateOnly(2026, 1, 5), FechaHasta = new DateOnly(2026, 1, 9), DiasHabiles = 5,
                Estado = Gente360.Dominio.Vacaciones.EstadoSolicitud.Aprobada, SolicitadoPor = u, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.SolicitudesVacaciones.Add(s);
            await db.SaveChangesAsync();
            sol = s.Id;
            db.Bitacora.Add(new Bitacora { InstitucionId = inst, UsuarioId = u, Accion = "vacaciones_solicitud_rechazada", Entidad = "solicitudvacaciones", EntidadId = sol.ToString(), Fecha = Ahora });
            await db.SaveChangesAsync();
        }
        await using var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorEventos(app, new NotificacionRepositorio(app), new EntregaRepositorio(app),
            new CursorNotificacionRepositorio(app), new ResolutorDestinatarios(app));
        Assert.Equal(1, await gen.GenerarEventosAsync(inst, Ahora));

        await using var adm = d.Admin();
        var n = Assert.Single(await adm.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync());
        Assert.Equal(u, n.UsuarioId);
        Assert.Equal("Solicitud de vacaciones rechazada", n.Titulo);
        Assert.Equal("Tu solicitud de vacaciones fue rechazada.", n.Cuerpo);
        Assert.Equal("/mis-vacaciones", n.Ruta);
    }

    [Fact]
    public void Catalogo_define_los_cuatro_tipos_del_manual_con_sus_reglas()
    {
        var nv = CatalogoTiposNotificacion.Para("manual_puesto_nueva_version")!;
        Assert.Contains(nv.Destinos, r => r is ReglaDestino.AprobadorManualPuestos);
        foreach (var t in new[] { "manual_puesto_aprobado", "manual_puesto_rechazado", "manual_puesto_devuelto" })
        {
            var e = CatalogoTiposNotificacion.Para(t)!;
            Assert.Contains(e.Destinos, r => r is ReglaDestino.Solicitante);
            Assert.Contains(e.Destinos, r => r is ReglaDestino.RolConPermiso { Recurso: "manual-puestos", Accion: "aprobar" });
            Assert.Contains(CanalEntrega.Correo, e.Canales);
        }
    }
}
