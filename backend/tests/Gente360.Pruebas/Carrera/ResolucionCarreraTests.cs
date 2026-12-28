using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Api.Endpoints;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Firma;
using Gente360.Dominio.ManualPuestos;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Pruebas.Integracion;
using Gente360.Pruebas.ManualPuestos;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Carrera;

/// <summary>
/// Inc 27 Task 19: resolver (aprobar con step-up o firma RUBRICA) y denegar una solicitud de carrera. Aprobar consolida en UNA transaccion:
/// reconocimientos por atestado (cada uno con su rige), novedades Alta y saldo de horas. Compuerta del servidor: sin bloqueos ni pendientes.
/// SoD: nadie resuelve su propio caso ni el que estudio.
/// </summary>
public class ResolucionCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Secreto = "secreto-de-avisos-rubrica-pruebas-0123456789";
    private record Crear(string Tipo, List<AtestadoRef> Atestados);
    private record AtestadoRef(string Tipo, long Id);
    private record Creada(long Id);
    private record JuicioIn(string Tipo, long Id, bool? Afin, string? Fundamento);
    private record CalcularIn(List<JuicioIn>? Juicios, object? RequisitoAMano);

    internal sealed record Mundo(DatosTenant D, long Inst, long PersonaId, long SolicitudId, long Grado, long Curso, long UsuarioSolicitante,
        long UsuarioAnalista, long UsuarioResolutor, long PersonaResolutor, FabricaManualRubrica? Fab, ClienteRubricaFalsoAccion? Rubrica);

    private static JuicioIn[] Juicios(long grado, long curso) =>
        [new("GradoAcademico", grado, true, "Afin a las funciones del puesto."), new("Capacitacion", curso, true, "Capacitacion afin a la clase.")];

    /// <summary>Mundo aprobable: manual vigente (requisito Licenciatura), evaluacion Excelente, esquema compuesto con holgura, jornada completa.</summary>
    internal async Task<Mundo> Armar(string sufijo, decimal proporcion = 1m, bool estudiar = true, bool conRubrica = false)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("res-" + sufijo);
        long personaId, resolutorPersona, grado, curso;
        await using (var db = d.Admin())
        {
            var cat = new CategoriaSalarial { InstitucionId = inst, CodigoCategoria = "C1", Tipo = TipoCategoriaSalarial.BaseMasPluses, MontoGlobal = 5_000_000m };
            db.CategoriasSalariales.Add(cat);
            await db.SaveChangesAsync();
            var clase = new ClasePuesto { InstitucionId = inst, Codigo = "PROF1", Nombre = "Profesional 1", CategoriaSalarialId = cat.Id };
            var jornada = new Jornada { InstitucionId = inst, Nombre = "J", Codigo = "J", Proporcion = proporcion };
            var persona = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "res-" + sufijo, Nombre = "N", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            var resolutor = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "res-r-" + sufijo, Nombre = "R", PrimerApellido = "B",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.ClasesPuesto.Add(clase); db.Jornadas.Add(jornada); db.Personas.AddRange(persona, resolutor);
            await db.SaveChangesAsync();
            personaId = persona.Id; resolutorPersona = resolutor.Id;
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = personaId, Puesto = "Analista", Clase = "PROF1", Jornada = "J", JornadaId = jornada.Id, Condicion = Condicion.Propiedad,
                VigenciaDesde = new(2015, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            db.EvaluacionesAnuales.Add(new EvaluacionAnual { InstitucionId = inst, PersonaId = personaId, Anio = DateTime.UtcNow.AddHours(-6).Year - 1, Calificacion = CalificacionEvaluacion.Excelente, Fuente = "RH" });
            db.SalariosReferencia.Add(new SalarioReferencia { InstitucionId = inst, PersonaId = personaId, SalarioCompuestoTotal = 1_000_000m, FechaCorte = DateOnly.FromDateTime(DateTime.UtcNow), Fuente = "planilla" });
            db.ValoresPuntoCarrera.Add(new ValorPuntoCarrera { InstitucionId = inst, Monto = 2273m, Resolucion = "R", VigenteDesde = new(2000, 1, 1) });
            foreach (var (tipo, puntos, horas) in new (string, decimal?, decimal?)[] { ("Aprovechamiento", null, 40m), ("Participacion", null, 80m), ("Maestria", 10m, null), ("Licenciatura", 5m, null), ("Bachillerato", 3m, null) })
                db.ReglasCarrera.Add(new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.AutoridadPresupuestaria, TipoAtestado = tipo, PuntosPorUnidad = puntos, HorasPorPunto = horas, MaxPuntosPorActividad = horas is null ? null : 5m, AniosVigencia = 5, Norma = "Decreto 42945-H", VigenteDesde = new(2000, 1, 1) });
            var catGrado = new CatalogoGradoAcademico { InstitucionId = inst, Nombre = "Licenciatura", TipoCategoria = TipoCategoriaGrado.Profesional };
            db.CatalogoGradosAcademicos.Add(catGrado);
            await db.SaveChangesAsync();
            db.DescripcionesPuesto.Add(new DescripcionPuesto
            {
                InstitucionId = inst, ClasePuestoId = clase.Id, Version = 1, Estado = EstadoDescripcionPuesto.Vigente, CodigoClase = "PROF1", Proposito = "p", ResultadosEsperados = "r",
                ImpactoGestion = "i", RelacionesTrabajo = "t", ActivosEquipoMateriales = "a", IndependenciaFuncional = "f", MedioAmbiente = "m", PersonalACargo = "0",
                CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow, CatalogoGradoAcademicoId = catGrado.Id,
            });
            var nivelBach = await db.NivelesAcademicos.Where(n => n.Nombre.StartsWith("Bachiller")).Select(n => n.Id).FirstAsync();
            var nivelMaestria = await db.NivelesAcademicos.Where(n => n.Nombre.StartsWith("Maestr")).Select(n => n.Id).FirstAsync();
            var edu = new InstitucionEducativa { Nombre = "Edu " + Guid.NewGuid().ToString("N") };
            db.InstitucionesEducativas.Add(edu);
            await db.SaveChangesAsync();
            GradoAcademico G(long nivel, string titulo, DateOnly f) => new()
            {
                InstitucionId = inst, PersonaId = personaId, EstadoVerificacion = EstadoVerificacion.Verificado, NivelAcademicoId = nivel, InstitucionEducativaId = edu.Id,
                Carrera = "X", Titulo = titulo, FechaObtencion = f, NumeroTituloRegistro = "1", FechaCreacion = DateTimeOffset.UtcNow,
            };
            var bach = G(nivelBach, "Bachillerato", new(2012, 1, 1));
            var maestria = G(nivelMaestria, "Maestria en Finanzas", new(2020, 1, 1));
            db.GradosAcademicos.AddRange(bach, maestria);
            var cap = new Capacitacion
            {
                InstitucionId = inst, PersonaId = personaId, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Aprovechamiento, Horas = 130m, FechaInicio = new(2025, 3, 1),
                Financiamiento = OrigenFinanciamiento.Propio, EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Capacitaciones.Add(cap);
            await db.SaveChangesAsync();
            grado = maestria.Id; curso = cap.Id;
            await ComprobantePruebas.SembrarAsync(db, inst, personaId, curso);
        }
        var uSol = await d.UsuarioPoblacion(inst, $"s{sufijo}@res.test", personaId);
        var uAnalista = await d.Usuario(inst, $"a{sufijo}@res.test", false, ("personas", "ver"), ("carrera", "gestionar"));
        var uResolutor = await d.UsuarioPoblacion(inst, $"r{sufijo}@res.test", resolutorPersona, ("personas", "ver"), ("personas", "ver.todas"), ("carrera", "resolver"));

        var cliSol = d.Cliente(uSol, inst);
        var r = await cliSol.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("GradoAcademico", grado), new("Capacitacion", curso)]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var sol = (await r.Content.ReadFromJsonAsync<Creada>())!.Id;
        if (estudiar)
        {
            var calc = await d.Cliente(uAnalista, inst).PostAsJsonAsync($"/carrera/solicitudes/{sol}/estudio/calcular", new CalcularIn([.. Juicios(grado, curso)], null));
            Assert.Equal(HttpStatusCode.OK, calc.StatusCode);
        }
        ClienteRubricaFalsoAccion? rubrica = null; FabricaManualRubrica? fab = null;
        if (conRubrica)
        {
            rubrica = new ClienteRubricaFalsoAccion();
            fab = new FabricaManualRubrica(pg.CadenaApp, rubrica, true, Secreto);
        }
        return new Mundo(d, inst, personaId, sol, grado, curso, uSol, uAnalista, uResolutor, resolutorPersona, fab, rubrica);
    }

    private static HttpClient Resolutor(Mundo m)
    {
        if (m.Fab is null) return m.D.Cliente(m.UsuarioResolutor, m.Inst);
        var c = m.Fab.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", m.UsuarioResolutor.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", m.Inst.ToString());
        return c;
    }

    private static string Url(Mundo m, string accion) => $"/carrera/solicitudes/{m.SolicitudId}/{accion}";

    private static Task<HttpResponseMessage> Aprobar(Mundo m, string? metodo = "stepup", object? extra = null, HttpClient? cli = null) =>
        (cli ?? Resolutor(m)).PostAprobarJsonAsync(Url(m, "resolver"), extra ?? new { metodo });

    private static async Task<SolicitudCarrera> Sol(Mundo m)
    {
        await using var db = m.D.Admin();
        return await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId);
    }

    // ---- Rama step-up / firma segun la institucion ----

    [Fact]
    public async Task Aprobar_pide_stepup_o_firma_segun_institucion()
    {
        // Sin confirmacion de identidad (step-up) la aprobacion se rechaza y no cambia nada.
        var m = await Armar("stepup");
        var sinStepUp = await Resolutor(m).PostAsJsonAsync(Url(m, "resolver"), new { metodo = "stepup" });
        Assert.Equal(HttpStatusCode.BadRequest, sinStepUp.StatusCode);
        Assert.Equal(EstadoSolicitud.EnEstudio, (await Sol(m)).Estado);
        // Firma digital con RUBRICA apagada para la institucion: 400, sin cambios; la rama step-up sigue disponible.
        var firmaApagada = await Aprobar(m, "firma");
        Assert.Equal(HttpStatusCode.BadRequest, firmaApagada.StatusCode);
        Assert.Equal(EstadoSolicitud.EnEstudio, (await Sol(m)).Estado);
        var invalido = await Aprobar(m, "otro");
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        var ok = await Aprobar(m);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var s = await Sol(m);
        Assert.Equal(EstadoSolicitud.Resuelta, s.Estado);
        Assert.Equal(m.UsuarioResolutor, s.ResolutorId);
        Assert.NotNull(s.FechaResolucion);

        // Con RUBRICA habilitada la rama firma deja la solicitud EnFirma y crea el paquete; el cierre lo hace el callback.
        var f = await Armar("firma", conRubrica: true);
        var rf = await Aprobar(f, "firma");
        Assert.Equal(HttpStatusCode.OK, rf.StatusCode);
        var json = await rf.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("EnFirma", json.GetProperty("estado").GetString());
        Assert.Equal("https://firma.test/firmar/PKG-ACC", json.GetProperty("urlFirma").GetString());
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(f.Rubrica!.UltimoPdf!, 0, 4));
        Assert.Equal(new[] { "res-r-firma" }, f.Rubrica.UltimosDatos!.Firmantes.ToArray());
        await using (var db = f.D.Admin())
        {
            var sf = await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == f.Inst);
            Assert.Equal(TipoFirma.ResolucionCarrera, sf.Tipo);
            Assert.Equal("solicitud_carrera", sf.EntidadTipo);
            Assert.Equal(f.SolicitudId, sf.EntidadId);
            Assert.Equal(f.PersonaId, sf.PersonaId); // el PDF firmado va al expediente del beneficiario
            Assert.Equal(EstadoFirma.Enviada, sf.Estado);
            Assert.Equal(0, await db.Reconocimientos.CountAsync(x => x.InstitucionId == f.Inst)); // nada se consolida hasta la firma
            Assert.Equal(0, await db.Novedades.CountAsync(x => x.InstitucionId == f.Inst));
        }
        Assert.Equal(EstadoSolicitud.EnFirma, (await Sol(f)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(f, "firma")).StatusCode); // ya esta en firma
    }

    [Fact]
    public async Task Callback_de_firma_completada_consolida_una_sola_vez_y_el_fallo_no_deja_nada_a_medias()
    {
        var f = await Armar("cb", conRubrica: true);
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(f, "firma")).StatusCode);
        string referencia;
        await using (var db0 = f.D.Admin())
            referencia = (await db0.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == f.Inst)).ReferenciaExterna;
        var pdf = Encoding.UTF8.GetBytes("%PDF-firmado-" + Guid.NewGuid());
        var evento = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK, (await Entregar(f, referencia, "Completado", evento, pdf)).StatusCode);

        var s = await Sol(f);
        Assert.Equal(EstadoSolicitud.Resuelta, s.Estado);
        Assert.NotNull(s.FirmaId);
        Assert.NotNull(s.DocumentoResolucionId);
        await using (var db = f.D.Admin())
        {
            Assert.Equal(2, await db.Reconocimientos.CountAsync(x => x.InstitucionId == f.Inst && x.SolicitudId == f.SolicitudId));
            Assert.Equal(2, await db.Novedades.CountAsync(x => x.InstitucionId == f.Inst && x.Tipo == TipoNovedad.Alta));
        }
        // Entrega repetida (mismo evento y otro): sin efectos.
        Assert.Equal(HttpStatusCode.OK, (await Entregar(f, referencia, "Completado", evento, pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Entregar(f, referencia, "Completado", Guid.NewGuid(), pdf)).StatusCode);
        await using (var db = f.D.Admin())
            Assert.Equal(2, await db.Reconocimientos.CountAsync(x => x.InstitucionId == f.Inst));

        // Fallo a mitad de la consolidacion: otro proceso reconocio el curso entre la firma y el callback -> NADA se consolida.
        var g = await Armar("cbfallo", conRubrica: true);
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(g, "firma")).StatusCode);
        string refG;
        await using (var db1 = g.D.Admin())
        {
            refG = (await db1.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == g.Inst)).ReferenciaExterna;
            var regla = await db1.ReglasCarrera.FirstAsync(x => x.InstitucionId == g.Inst && x.TipoAtestado == "Aprovechamiento");
            db1.Reconocimientos.Add(new ReconocimientoCarrera
            {
                InstitucionId = g.Inst, PersonaId = g.PersonaId, AtestadoTipo = "Capacitacion", AtestadoId = g.Curso, Origen = OrigenReconocimiento.Local, Puntos = 1m,
                Rige = new(2020, 1, 1), ReglaAplicadaId = regla.Id, ValorPuntoSnapshot = 1m, Estado = EstadoReconocimiento.Vigente,
            });
            await db1.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await Entregar(g, refG, "Completado", Guid.NewGuid(), Encoding.UTF8.GetBytes("%PDF-x-" + Guid.NewGuid()))).StatusCode);
        Assert.Equal(EstadoSolicitud.EnFirma, (await Sol(g)).Estado); // el reclamo de estado se revirtio con el resto
        await using var db2 = g.D.Admin();
        Assert.Equal(1, await db2.Reconocimientos.CountAsync(x => x.InstitucionId == g.Inst)); // solo el que ya existia
        Assert.Equal(0, await db2.Novedades.CountAsync(x => x.InstitucionId == g.Inst));
        Assert.Equal(0, await db2.SaldosHorasCarrera.CountAsync(x => x.InstitucionId == g.Inst));
        Assert.Equal(1, await db2.Bitacora.CountAsync(b => b.InstitucionId == g.Inst && b.Accion == "carrera_resolucion_firmada_sin_aplicar"));
    }

    [Fact]
    public async Task Callback_no_completada_devuelve_la_solicitud_a_estudio_para_reintentar()
    {
        var f = await Armar("cbnc", conRubrica: true);
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(f, "firma")).StatusCode);
        string referencia;
        await using (var db0 = f.D.Admin())
            referencia = (await db0.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == f.Inst)).ReferenciaExterna;
        Assert.Equal(HttpStatusCode.OK, (await Entregar(f, referencia, "Vencido", Guid.NewGuid(), null)).StatusCode);
        Assert.Equal(EstadoSolicitud.EnEstudio, (await Sol(f)).Estado);
        await using (var db = f.D.Admin())
            Assert.Equal(0, await db.Reconocimientos.CountAsync(x => x.InstitucionId == f.Inst));
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(f, "firma")).StatusCode); // se puede reintentar
    }

    // ---- Consolidacion ----

    [Fact]
    public async Task Aprobar_crea_novedad_alta()
    {
        var m = await Armar("alta");
        var r = await Aprobar(m);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var s = await Sol(m);
        var recibo = DateOnly.FromDateTime(s.FechaRecibo.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var rige = CalculadoraFechasCarrera.RigeAjuste(recibo);
        await using var db = m.D.Admin();
        var recs = await db.Reconocimientos.AsNoTracking().Where(x => x.InstitucionId == m.Inst).OrderBy(x => x.Puntos).ToListAsync();
        Assert.Equal(2, recs.Count);
        Assert.Equal([3m, 10m], recs.Select(x => x.Puntos).ToArray()); // curso 130 h = 3 puntos; maestria = 10
        Assert.All(recs, x =>
        {
            Assert.Equal(OrigenReconocimiento.Local, x.Origen);
            Assert.Equal(EstadoReconocimiento.Vigente, x.Estado);
            Assert.Equal(m.SolicitudId, x.SolicitudId);
            Assert.Equal(m.PersonaId, x.PersonaId);
            Assert.Equal(rige, x.Rige);
            Assert.Equal(rige.AddYears(5).AddDays(-1), x.UltimoDiaPago);
            Assert.Equal(2273m, x.ValorPuntoSnapshot);
        });
        Assert.Contains(recs, x => x.AtestadoTipo == "GradoAcademico" && x.AtestadoId == m.Grado);
        Assert.Contains(recs, x => x.AtestadoTipo == "Capacitacion" && x.AtestadoId == m.Curso);

        var novedades = await db.Novedades.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync();
        Assert.Equal(2, novedades.Count);
        Assert.All(novedades, n =>
        {
            Assert.Equal(TipoNovedad.Alta, n.Tipo);
            Assert.Equal(EstadoEntrega.Pendiente, n.EstadoEntrega);
            Assert.Equal(rige, n.FechaEfectiva);
            Assert.Equal(1m, n.Proporcion);
            var rec = recs.Single(x => x.Id == n.ReconocimientoId);
            Assert.Equal(rec.Puntos, n.Puntos);
            Assert.Equal(rec.Puntos * 2273m, n.Valor); // Valor = MONTO (puntos x valor del punto), no el valor por punto
        });
        // Saldo del curso: 130 h = 3 puntos (120 h) + 10 h sobrantes.
        var saldo = await db.SaldosHorasCarrera.AsNoTracking().SingleAsync(x => x.InstitucionId == m.Inst && x.PersonaId == m.PersonaId);
        Assert.Equal(ModalidadCurso.Aprovechamiento, saldo.Modalidad);
        Assert.Equal(130m, saldo.HorasRecibidas);
        Assert.Equal(120m, saldo.HorasUsadas);
        Assert.Equal(10m, saldo.HorasDisponibles);
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "carrera_solicitud_resuelta"));

        // No se puede resolver dos veces.
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m)).StatusCode);
        Assert.Equal(2, await db.Novedades.CountAsync(x => x.InstitucionId == m.Inst));
    }

    [Fact]
    public async Task Aprobar_proporciona_la_novedad_por_la_jornada_y_notifica_al_solicitante()
    {
        var m = await Armar("prop", proporcion: 0.5m);
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(m)).StatusCode);
        await using (var db = m.D.Admin())
            Assert.All(await db.Novedades.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync(), n => Assert.Equal(0.5m, n.Proporcion));

        await using var dbApp = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst });
        var gen = new GeneradorEventos(dbApp, new NotificacionRepositorio(dbApp), new EntregaRepositorio(dbApp), new CursorNotificacionRepositorio(dbApp), new ResolutorDestinatarios(dbApp));
        await gen.GenerarEventosAsync(m.Inst, DateTimeOffset.UtcNow);
        await using var db2 = m.D.Admin();
        var n = Assert.Single(await db2.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.Tipo == "carrera_solicitud_resuelta").ToListAsync());
        Assert.Equal(m.UsuarioSolicitante, n.UsuarioId);
    }

    // ---- Compuerta del servidor (carry T16) ----

    [Fact]
    public async Task No_se_aprueba_con_bloqueos_legales_ni_con_pendientes()
    {
        // Bloqueo legal: jornada menor a medio tiempo.
        var b = await Armar("bloq", proporcion: 0.25m);
        var rb = await Aprobar(b);
        Assert.Equal(HttpStatusCode.Conflict, rb.StatusCode);
        Assert.NotEmpty((await rb.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("bloqueos").EnumerateArray());
        Assert.Equal(EstadoSolicitud.EnEstudio, (await Sol(b)).Estado);

        // Pendientes: sin estudio no hay juicios de afinidad persistidos y el cuerpo no los trae.
        var p = await Armar("pend", estudiar: false);
        var rp = await Aprobar(p);
        Assert.Equal(HttpStatusCode.Conflict, rp.StatusCode);
        Assert.NotEmpty((await rp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pendientes").EnumerateArray());
        await using (var db = p.D.Admin())
        {
            Assert.Equal(0, await db.Reconocimientos.CountAsync(x => x.InstitucionId == p.Inst));
            Assert.Equal(0, await db.Novedades.CountAsync(x => x.InstitucionId == p.Inst));
        }
        Assert.Equal(EstadoSolicitud.Recibida, (await Sol(p)).Estado);
    }

    [Fact]
    public async Task El_resolutor_persiste_los_juicios_de_afinidad_al_resolver_y_el_estudio_los_recuerda()
    {
        var m = await Armar("juicio", estudiar: false);
        // Un juicio sin fundamento no vale: sigue pendiente.
        var sinFundamento = await Aprobar(m, extra: new { metodo = "stepup", juicios = new[] { new JuicioIn("GradoAcademico", m.Grado, true, "  "), new JuicioIn("Capacitacion", m.Curso, true, "ok afin") } });
        Assert.Equal(HttpStatusCode.Conflict, sinFundamento.StatusCode);

        var ok = await Aprobar(m, extra: new { metodo = "stepup", juicios = Juicios(m.Grado, m.Curso) });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        await using var db = m.D.Admin();
        var filas = await db.JuiciosCarrera.AsNoTracking().Where(x => x.SolicitudId == m.SolicitudId).ToListAsync();
        Assert.Equal(2, filas.Count);
        Assert.All(filas, f => { Assert.True(f.Afin); Assert.False(string.IsNullOrWhiteSpace(f.Fundamento)); Assert.Equal(m.UsuarioResolutor, f.UsuarioId); });
        // El GET del estudio ya no es amnesico: lee lo persistido.
        var e = await m.D.Cliente(m.UsuarioAnalista, m.Inst).GetFromJsonAsync<JsonElement>($"/carrera/solicitudes/{m.SolicitudId}/estudio");
        Assert.DoesNotContain(e.GetProperty("items").EnumerateArray(), i => i.GetProperty("codigo").GetString() == "Afinidad" && i.GetProperty("resultado").GetString() == "PorRevisar");
    }

    [Fact]
    public async Task Aprobar_sin_puntos_a_reconocer_se_rechaza()
    {
        var m = await Armar("cero");
        // El unico atestado que puntuaba ya fue reconocido: queda un bloqueo legal (reconocimiento unico).
        await using (var db = m.D.Admin())
        {
            var regla = await db.ReglasCarrera.FirstAsync(x => x.InstitucionId == m.Inst && x.TipoAtestado == "Maestria");
            db.Reconocimientos.Add(new ReconocimientoCarrera
            {
                InstitucionId = m.Inst, PersonaId = m.PersonaId, AtestadoTipo = "GradoAcademico", AtestadoId = m.Grado, Origen = OrigenReconocimiento.Local, Puntos = 1m,
                Rige = new(2020, 1, 1), ReglaAplicadaId = regla.Id, ValorPuntoSnapshot = 1m, Estado = EstadoReconocimiento.Vigente,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m)).StatusCode);
    }

    // ---- Denegar ----

    [Fact]
    public async Task Denegar_exige_motivo_e_informa_plazo_de_recurso()
    {
        var m = await Armar("deniega");
        var cli = Resolutor(m);
        foreach (var motivo in new string?[] { null, "", "   " })
            Assert.Equal(HttpStatusCode.BadRequest, (await cli.PostAsJsonAsync(Url(m, "denegar"), new { motivo })).StatusCode);
        Assert.Equal(EstadoSolicitud.EnEstudio, (await Sol(m)).Estado);

        var r = await cli.PostAsJsonAsync(Url(m, "denegar"), new { motivo = "No cumple el requisito de afinidad." });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Denegada", json.GetProperty("estado").GetString());
        // Recurso: 3 dias habiles a partir del dia siguiente (calendario habil de la institucion).
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        var esperado = CalculadoraFechasCarrera.PlazoRecurso(hoy, 3, new HashSet<DateOnly>());
        var plazo = DateOnly.Parse(json.GetProperty("plazoRecurso").GetString()!);
        Assert.InRange(plazo.DayNumber, esperado.DayNumber - 1, esperado.DayNumber + 1);
        Assert.Equal(3, json.GetProperty("diasHabilesRecurso").GetInt32());

        var s = await Sol(m);
        Assert.Equal(EstadoSolicitud.Denegada, s.Estado);
        Assert.Equal("No cumple el requisito de afinidad.", s.MotivoDenegacion);
        Assert.Equal(plazo, s.PlazoRecurso);
        Assert.Equal(m.UsuarioResolutor, s.ResolutorId);
        await using (var db = m.D.Admin())
        {
            Assert.Equal(0, await db.Reconocimientos.CountAsync(x => x.InstitucionId == m.Inst));
            Assert.Equal(0, await db.Novedades.CountAsync(x => x.InstitucionId == m.Inst));
        }

        // El aviso al solicitante informa el motivo y el plazo.
        await using var dbApp = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst });
        var gen = new GeneradorEventos(dbApp, new NotificacionRepositorio(dbApp), new EntregaRepositorio(dbApp), new CursorNotificacionRepositorio(dbApp), new ResolutorDestinatarios(dbApp));
        await gen.GenerarEventosAsync(m.Inst, DateTimeOffset.UtcNow);
        await using var db2 = m.D.Admin();
        var n = Assert.Single(await db2.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.Tipo == "carrera_solicitud_denegada").ToListAsync());
        Assert.Equal(m.UsuarioSolicitante, n.UsuarioId);
        Assert.Contains("No cumple el requisito de afinidad.", n.Cuerpo);
        Assert.Contains(plazo.ToString("dd/MM/yyyy"), n.Cuerpo);

        // Una solicitud ya denegada no se vuelve a resolver.
        Assert.Equal(HttpStatusCode.Conflict, (await cli.PostAsJsonAsync(Url(m, "denegar"), new { motivo = "otra vez" })).StatusCode);
    }

    [Fact]
    public void Plazo_de_recurso_cuenta_dias_habiles_sin_fines_de_semana_ni_feriados()
    {
        var viernes = new DateOnly(2026, 12, 4);
        Assert.Equal(new DateOnly(2026, 12, 9), CalculadoraFechasCarrera.PlazoRecurso(viernes, 3, new HashSet<DateOnly>())); // lun, mar, mie
        Assert.Equal(new DateOnly(2026, 12, 10), CalculadoraFechasCarrera.PlazoRecurso(viernes, 3, new HashSet<DateOnly> { new(2026, 12, 7) })); // el lunes es feriado
    }

    // ---- Separacion de funciones ----

    [Fact]
    public async Task No_puede_resolver_el_propio_caso_ni_el_que_estudio()
    {
        var m = await Armar("sod");
        // Propio caso: el solicitante, aunque tenga el permiso (incluso siendo admin), recibe 403.
        var uPropio = await m.D.UsuarioPoblacion(m.Inst, "propio@sod.test", m.PersonaId, ("personas", "ver"), ("carrera", "resolver"));
        var cPropio = m.D.Cliente(uPropio, m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m, cli: cPropio)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cPropio.PostAsJsonAsync(Url(m, "denegar"), new { motivo = "x" })).StatusCode);
        var uAdminPropio = await m.D.Usuario(m.Inst, "adminpropio@sod.test", true);
        await using (var db = m.D.Admin())
            await db.Usuarios.Where(u => u.Id == uAdminPropio).ExecuteUpdateAsync(s => s.SetProperty(u => u.PersonaId, m.PersonaId));
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m, cli: m.D.Cliente(uAdminPropio, m.Inst))).StatusCode);

        // Quien estudio (calculo el estudio) no resuelve, aunque tenga carrera.resolver.
        var uEstudio = await m.D.Usuario(m.Inst, "estudio@sod.test", false, ("personas", "ver"), ("carrera", "gestionar"), ("carrera", "resolver"));
        var cEstudio = m.D.Cliente(uEstudio, m.Inst);
        Assert.Equal(HttpStatusCode.OK, (await cEstudio.PostAsJsonAsync(Url(m, "estudio/calcular"), new CalcularIn([.. Juicios(m.Grado, m.Curso)], null))).StatusCode);
        Assert.Equal(m.UsuarioAnalista == uEstudio ? 0 : uEstudio, (await Sol(m)).ResponsableEstudioId);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m, cli: cEstudio)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cEstudio.PostAsJsonAsync(Url(m, "denegar"), new { motivo = "x" })).StatusCode);
        // Tampoco quien estudio ANTES y luego otro volvio a calcular: el historial de estudios cuenta.
        var uOtro = await m.D.Usuario(m.Inst, "otro@sod.test", false, ("personas", "ver"), ("carrera", "gestionar"));
        Assert.Equal(HttpStatusCode.OK, (await m.D.Cliente(uOtro, m.Inst).PostAsJsonAsync(Url(m, "estudio/calcular"), new CalcularIn([.. Juicios(m.Grado, m.Curso)], null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m, cli: cEstudio)).StatusCode);

        Assert.Equal(EstadoSolicitud.EnEstudio, (await Sol(m)).Estado);
        // Un tercero con el permiso si resuelve.
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(m)).StatusCode);
    }

    [Fact]
    public async Task Resolver_exige_el_permiso_carrera_resolver_y_alcance()
    {
        var m = await Armar("perm");
        var sinPermiso = m.D.Cliente(await m.D.Usuario(m.Inst, "gest@perm.test", false, ("personas", "ver"), ("carrera", "gestionar")), m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m, cli: sinPermiso)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.PostAsJsonAsync(Url(m, "denegar"), new { motivo = "x" })).StatusCode);
        // Fuera de alcance: no revela existencia.
        var fuera = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "fuera@perm.test", null, ("personas", "ver"), ("carrera", "resolver")), m.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await Aprobar(m, cli: fuera)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Resolutor(m).PostAprobarJsonAsync($"/carrera/solicitudes/999999/resolver", new { metodo = "stepup" })).StatusCode);
    }

    // ---- PDF ----

    private static ResolucionCarreraPdfDatos DatosPdf() => new(
        "SC-000012", "Instituto de Fomento y Asesor\u00eda Municipal", "Ana Mar\u00eda Mora Jim\u00e9nez", "1-0234-0567", "Ajuste", new DateOnly(2026, 3, 10),
        2273m, 1m, "Resolutora Uno", new DateOnly(2026, 6, 20),
        [
            new("Maestr\u00eda en Finanzas", 10m, "Decreto 42945-H", new DateOnly(2026, 7, 1), new DateOnly(2031, 6, 30)),
            new("Curso de Excel", 3m, "Decreto 42945-H", new DateOnly(2026, 7, 1), new DateOnly(2031, 6, 30)),
        ]);

    [Fact]
    public void Pdf_detalla_atestado_puntos_norma_rige_ultimo_dia()
    {
        var datos = DatosPdf();
        var filas = GeneradorResolucionCarreraPdf.Filas(datos);
        Assert.Equal(2, filas.Count);
        Assert.Contains("Maestr\u00eda en Finanzas", filas[0]);
        Assert.Contains("10", filas[0]);
        Assert.Contains("Decreto 42945-H", filas[0]);
        Assert.Contains("01/07/2026", filas[0]);   // rige
        Assert.Contains("30/06/2031", filas[0]);   // ultimo dia de pago
        Assert.Contains("Curso de Excel", filas[1]);
        Assert.Contains("3", filas[1]);
        // Encabezados de columna: el documento los rotula.
        Assert.Equal(["Atestado", "Puntos", "Norma", "Rige", "\u00daltimo d\u00eda de pago"], GeneradorResolucionCarreraPdf.Encabezados);

        var pdf = new GeneradorResolucionCarreraPdf().Generar(datos);
        Assert.True(pdf.Length > 1024);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal(2, GeneradorResolucionCarreraPdf.Filas(datos with { Lineas = [datos.Lineas[0], datos.Lineas[1]] }).Count);
    }

    // ---- Guardas de BD (T4-m2) y RLS de tablas nuevas ----

    [Fact]
    public async Task Saldo_tiene_guarda_de_bd_unica_por_persona_y_modalidad_y_no_negativa()
    {
        var m = await Armar("saldo", estudiar: false);
        await using (var db = m.D.Admin())
        {
            db.SaldosHorasCarrera.Add(new SaldoHorasCarrera { InstitucionId = m.Inst, PersonaId = m.PersonaId, Modalidad = ModalidadCurso.Participacion, HorasRecibidas = 8, HorasDisponibles = 8 });
            await db.SaveChangesAsync();
        }
        await using (var db = m.D.Admin())
        {
            db.SaldosHorasCarrera.Add(new SaldoHorasCarrera { InstitucionId = m.Inst, PersonaId = m.PersonaId, Modalidad = ModalidadCurso.Participacion, HorasRecibidas = 1, HorasDisponibles = 1 });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("23505", (ex.InnerException as PostgresException)?.SqlState);
        }
        await using (var db = m.D.Admin())
        {
            db.SaldosHorasCarrera.Add(new SaldoHorasCarrera { InstitucionId = m.Inst, PersonaId = m.PersonaId, Modalidad = ModalidadCurso.Aprovechamiento, HorasRecibidas = 5, HorasDisponibles = -1 });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("23514", (ex.InnerException as PostgresException)?.SqlState);
        }
    }

    [Fact]
    public async Task Tablas_nuevas_de_resolucion_no_se_fugan_entre_instituciones()
    {
        var a = await Armar("fuga-a");
        var b = await Armar("fuga-b");
        Assert.Equal(HttpStatusCode.OK, (await Aprobar(b, extra: new { metodo = "stepup" })).StatusCode); // deja lineas de plan en B
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a.Inst }))
        {
            Assert.Empty(await dbA.JuiciosCarrera.AsNoTracking().Where(x => x.InstitucionId == b.Inst).ToListAsync());
            Assert.Empty(await dbA.LineasResolucionCarrera.AsNoTracking().Where(x => x.InstitucionId == b.Inst).ToListAsync());
            Assert.NotEmpty(await dbA.JuiciosCarrera.AsNoTracking().ToListAsync()); // los propios si se ven
            // Escribir en nombre de otra institucion: RLS lo rechaza.
            dbA.JuiciosCarrera.Add(new JuicioAfinidadCarrera { InstitucionId = b.Inst, SolicitudId = b.SolicitudId, AtestadoTipo = "Capacitacion", AtestadoId = 999, Afin = true, Fundamento = "x", UsuarioId = a.UsuarioAnalista, Fecha = DateTimeOffset.UtcNow });
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b.Inst });
        Assert.NotEmpty(await dbB.LineasResolucionCarrera.AsNoTracking().ToListAsync());
        Assert.All(await dbB.LineasResolucionCarrera.AsNoTracking().ToListAsync(), l => Assert.Equal(b.Inst, l.InstitucionId));
    }

    // ---- Callback RUBRICA (resumen firmado con HMAC sobre los bytes crudos) ----

    private static async Task<HttpResponseMessage> Entregar(Mundo m, string referencia, string estadoPaquete, Guid evento, byte[]? pdf)
    {
        var docs = pdf is null ? Array.Empty<object>() : [new { orden = 1, titulo = "Resolucion", nombreArchivo = "resolucion.pdf", estado = "Completada", motivoRechazo = (string?)null, sha256 = Convert.ToHexStringLower(SHA256.HashData(pdf)) }];
        var resumen = JsonSerializer.SerializeToUtf8Bytes(new { eventoId = evento, codigo = "PKG-ACC", referenciaExterna = referencia, estado = estadoPaquete, fecha = DateTime.UtcNow, documentos = docs },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var cuerpo = new MultipartFormDataContent();
        var parte = new ByteArrayContent(resumen);
        parte.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        cuerpo.Add(parte, "resumen");
        if (pdf is not null)
        {
            var p = new ByteArrayContent(pdf);
            p.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            cuerpo.Add(p, "documento-1", "resolucion.pdf");
        }
        var req = new HttpRequestMessage(HttpMethod.Post, RubricaCallbackEndpoints.Ruta) { Content = cuerpo };
        req.Headers.TryAddWithoutValidation(RubricaCallbackEndpoints.CabeceraFirma,
            "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secreto), resumen)));
        req.Headers.TryAddWithoutValidation(RubricaCallbackEndpoints.CabeceraEvento, evento.ToString());
        return await m.Fab!.CreateClient().SendAsync(req);
    }
}
