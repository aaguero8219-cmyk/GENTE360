using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.ManualPuestos;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 20: revision de carrera por movimientos de personal (ascenso/traslado, jornada, cese).</summary>
public class RevisionPorMovimientoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed class RelojFijo : IReloj { public DateOnly HoyCR() => new(2027, 3, 1); }

    private sealed record Base(DatosTenant D, long Inst, long PersonaId, long ReglaId, long JornadaCompleta, long JornadaMitad, long JornadaCuarto,
        long RecLicenciatura, long RecMaestria, long GradoLic, long GradoMae);

    private async Task<Base> Preparar(string codigo, ModoActivacionCarrera modo = ModoActivacionCarrera.Completo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await d.Usuario(inst, $"rh@{codigo}.test", false, ("personas", "ver.todas"));
        await using var db = d.Admin();
        var persona = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "5-5555-" + codigo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var regla = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2020, 1, 1) };
        db.Personas.Add(persona);
        db.ReglasCarrera.Add(regla);
        db.ParametrosCarrera.Add(new ParametrosCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, ModoActivacion = modo });
        var j1 = new Jornada { InstitucionId = inst, Nombre = "Completa", Codigo = "C", Proporcion = 1m };
        var j2 = new Jornada { InstitucionId = inst, Nombre = "Mitad", Codigo = "M", Proporcion = 0.5m };
        var j3 = new Jornada { InstitucionId = inst, Nombre = "Cuarto", Codigo = "Q", Proporcion = 0.25m };
        db.Jornadas.AddRange(j1, j2, j3);
        var nivelLic = await db.NivelesAcademicos.Where(n => n.Nombre == "Licenciatura").Select(n => n.Id).FirstAsync();
        var nivelMae = await db.NivelesAcademicos.Where(n => n.Nombre.StartsWith("Maestr")).Select(n => n.Id).FirstAsync();
        var edu = new InstitucionEducativa { Nombre = "Edu " + Guid.NewGuid().ToString("N") };
        db.InstitucionesEducativas.Add(edu);
        await db.SaveChangesAsync();
        GradoAcademico G(long nivel, string titulo) => new()
        {
            InstitucionId = inst, PersonaId = persona.Id, EstadoVerificacion = EstadoVerificacion.Verificado, NivelAcademicoId = nivel, InstitucionEducativaId = edu.Id,
            Carrera = "X", Titulo = titulo, FechaObtencion = new(2020, 1, 1), NumeroTituloRegistro = "1", FechaCreacion = DateTimeOffset.UtcNow,
        };
        var gl = G(nivelLic, "Licenciatura en Derecho");
        var gm = G(nivelMae, "Maestria en Gestion");
        db.GradosAcademicos.AddRange(gl, gm);
        await db.SaveChangesAsync();
        ReconocimientoCarrera R(long gradoId) => new()
        {
            InstitucionId = inst, PersonaId = persona.Id, AtestadoTipo = "GradoAcademico", AtestadoId = gradoId, Origen = OrigenReconocimiento.Local,
            Puntos = 6m, Rige = new(2024, 3, 1), UltimoDiaPago = new(2030, 3, 1), ReglaAplicadaId = regla.Id, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
        };
        var rl = R(gl.Id);
        var rm = R(gm.Id);
        db.Reconocimientos.AddRange(rl, rm);
        await db.SaveChangesAsync();
        return new Base(d, inst, persona.Id, regla.Id, j1.Id, j2.Id, j3.Id, rl.Id, rm.Id, gl.Id, gm.Id);
    }

    /// <summary>Clase NUEVA cuyo manual vigente exige Licenciatura (la Maestria NO es requisito).</summary>
    private static async Task ClaseConManual(Base b, string codigo, string gradoRequerido)
    {
        await using var db = b.D.Admin();
        var clase = new ClasePuesto { InstitucionId = b.Inst, Codigo = codigo, Nombre = codigo };
        var grado = new CatalogoGradoAcademico { InstitucionId = b.Inst, Nombre = gradoRequerido, TipoCategoria = TipoCategoriaGrado.Profesional };
        db.ClasesPuesto.Add(clase);
        db.CatalogoGradosAcademicos.Add(grado);
        await db.SaveChangesAsync();
        db.DescripcionesPuesto.Add(new DescripcionPuesto
        {
            InstitucionId = b.Inst, ClasePuestoId = clase.Id, Version = 1, Estado = EstadoDescripcionPuesto.Vigente, CodigoClase = codigo, Proposito = "p", ResultadosEsperados = "r",
            ImpactoGestion = "i", RelacionesTrabajo = "t", ActivosEquipoMateriales = "a", IndependenciaFuncional = "f", MedioAmbiente = "m", PersonalACargo = "0",
            CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow, CatalogoGradoAcademicoId = grado.Id,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<(long Anterior, long Nuevo)> Nombramientos(Base b, string claseAnt, long jornadaAnt, string claseNueva, long jornadaNueva, DateOnly rige)
    {
        await using var db = b.D.Admin();
        Nombramiento N(string clase, long j, DateOnly desde, DateOnly? hasta) => new()
        {
            InstitucionId = b.Inst, PersonaId = b.PersonaId, Puesto = "P", Clase = clase, Jornada = "J", JornadaId = j, Condicion = Condicion.Propiedad,
            VigenciaDesde = desde, VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        };
        var ant = N(claseAnt, jornadaAnt, new(2020, 1, 1), rige);
        var nue = N(claseNueva, jornadaNueva, rige, null);
        db.Nombramientos.AddRange(ant, nue);
        await db.SaveChangesAsync();
        return (ant.Id, nue.Id);
    }

    private static async Task Procesar(Base b, MovimientoPersonal m)
    {
        await using var db = b.D.Admin();
        await new RevisionPorMovimiento(db, new ReconocimientoRepositorio(db), new NotificacionRepositorio(db), new ResolutorDestinatarios(db), new RelojFijo())
            .ProcesarAsync(m, default);
    }

    private static MovimientoPersonal Mov(Base b, DateOnly rige, long ant, long nue) =>
        new(b.Inst, b.PersonaId, TipoMovimientoPersonal.Aplicacion, rige, ant, nue);

    [Fact]
    public async Task Ascenso_crea_tarea_con_atestados_afectados()
    {
        var b = await Preparar("rpm-tarea");
        await ClaseConManual(b, "PROF2", "Licenciatura");
        var rige = new DateOnly(2027, 2, 1);
        var (ant, nue) = await Nombramientos(b, "PROF1", b.JornadaCompleta, "PROF2", b.JornadaCompleta, rige);

        await Procesar(b, Mov(b, rige, ant, nue));

        await using var db = b.D.Admin();
        var tareas = await db.Notificaciones.AsNoTracking().Where(n => n.InstitucionId == b.Inst && n.Tipo == RevisionPorMovimiento.TipoRevision).ToListAsync();
        var t = Assert.Single(tareas);
        Assert.Contains("Licenciatura en Derecho", t.Cuerpo);
        Assert.DoesNotContain("Maestria en Gestion", t.Cuerpo); // la maestria no es requisito de la clase nueva: no esta afectada
        Assert.Equal(b.PersonaId.ToString(), t.EntidadId);
    }

    [Fact]
    public async Task Titulo_que_ahora_es_requisito_se_cierra_desde_el_rige_del_movimiento()
    {
        var b = await Preparar("rpm-cierre");
        await ClaseConManual(b, "PROF2", "Licenciatura");
        var rige = new DateOnly(2027, 2, 1);
        var (ant, nue) = await Nombramientos(b, "PROF1", b.JornadaCompleta, "PROF2", b.JornadaCompleta, rige);

        await Procesar(b, Mov(b, rige, ant, nue));
        await Procesar(b, Mov(b, rige, ant, nue)); // idempotente

        await using var db = b.D.Admin();
        var lic = await db.Reconocimientos.AsNoTracking().SingleAsync(r => r.Id == b.RecLicenciatura);
        Assert.Equal(EstadoReconocimiento.Historico, lic.Estado);
        Assert.Equal(CausaCierre.TituloRequisito, lic.CausaCierre);
        Assert.Equal(rige.AddDays(-1), lic.UltimoDiaPago); // ultimo dia pagado inclusivo = dia antes del rige; contiguo con el nombramiento nuevo
        var mae = await db.Reconocimientos.AsNoTracking().SingleAsync(r => r.Id == b.RecMaestria);
        Assert.Equal(EstadoReconocimiento.Vigente, mae.Estado);
        var baja = await db.Novedades.AsNoTracking().SingleAsync(n => n.ReconocimientoId == b.RecLicenciatura && n.Tipo == TipoNovedad.Baja);
        Assert.Equal(rige, baja.FechaEfectiva);
        Assert.Equal(6m * 1500m, baja.Valor);
    }

    [Fact]
    public async Task Cambio_de_jornada_genera_novedad_con_nueva_proporcion()
    {
        var b = await Preparar("rpm-jornada");
        var rige = new DateOnly(2027, 2, 1);
        var (ant, nue) = await Nombramientos(b, "PROF1", b.JornadaCompleta, "PROF1", b.JornadaMitad, rige);

        await Procesar(b, Mov(b, rige, ant, nue));

        await using var db = b.D.Admin();
        var cambios = await db.Novedades.AsNoTracking().Where(n => n.PersonaId == b.PersonaId && n.Tipo == TipoNovedad.Cambio).ToListAsync();
        Assert.Equal(2, cambios.Count); // una por reconocimiento vigente
        Assert.All(cambios, c =>
        {
            Assert.Equal(0.5m, c.Proporcion);
            Assert.Equal(6m * 1500m, c.Valor); // Valor = MONTO (Puntos x valor del punto); planilla paga Valor x Proporcion
            Assert.Equal(rige, c.FechaEfectiva);
            Assert.Equal(EstadoEntrega.Pendiente, c.EstadoEntrega);
        });
        Assert.Equal(2, await db.Reconocimientos.CountAsync(r => r.PersonaId == b.PersonaId && r.Estado == EstadoReconocimiento.Vigente));
    }

    [Fact]
    public async Task Jornada_inferior_a_medio_tiempo_pide_resolver_continuidad()
    {
        var b = await Preparar("rpm-cuarto");
        var rige = new DateOnly(2027, 2, 1);
        var (ant, nue) = await Nombramientos(b, "PROF1", b.JornadaCompleta, "PROF1", b.JornadaCuarto, rige);

        await Procesar(b, Mov(b, rige, ant, nue));

        await using var db = b.D.Admin();
        Assert.Single(await db.Notificaciones.AsNoTracking().Where(n => n.InstitucionId == b.Inst && n.Tipo == RevisionPorMovimiento.TipoContinuidad).ToListAsync());
        Assert.False(await db.Novedades.AnyAsync(n => n.PersonaId == b.PersonaId)); // no se sigue en silencio
        Assert.Equal(2, await db.Reconocimientos.CountAsync(r => r.PersonaId == b.PersonaId && r.Estado == EstadoReconocimiento.Vigente));
    }

    [Fact]
    public async Task Cese_cierra_todos_los_reconocimientos()
    {
        var b = await Preparar("rpm-cese");
        await using (var db0 = b.D.Admin())
        {
            db0.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, Puesto = "P", Clase = "PROF1", Jornada = "J", JornadaId = b.JornadaCompleta, Condicion = Condicion.Propiedad,
                VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db0.SaveChangesAsync();
        }
        var fecha = new DateOnly(2027, 2, 15);
        await using (var db = b.D.Admin())
        {
            var revision = new RevisionPorMovimiento(db, new ReconocimientoRepositorio(db), new NotificacionRepositorio(db), new ResolutorDestinatarios(db), new RelojFijo());
            var (res, _) = await new NombramientoRepositorio(db, revision).CesarAsync(b.Inst, null, b.PersonaId, "Renuncia", fecha, null);
            Assert.Equal(ResultadoCese.Cesada, res);
        }

        await using var chk = b.D.Admin();
        var recs = await chk.Reconocimientos.AsNoTracking().Where(r => r.PersonaId == b.PersonaId).ToListAsync();
        Assert.All(recs, r =>
        {
            Assert.Equal(EstadoReconocimiento.Historico, r.Estado);
            Assert.Equal(CausaCierre.FinRelacion, r.CausaCierre);
            Assert.Equal(fecha.AddDays(-1), r.UltimoDiaPago);
        });
        Assert.Equal(2, await chk.Novedades.CountAsync(n => n.PersonaId == b.PersonaId && n.Tipo == TipoNovedad.Baja && n.FechaEfectiva == fecha));
    }

    [Fact]
    public async Task Sin_carrera_activa_la_revision_no_hace_nada()
    {
        var b = await Preparar("rpm-inactivo", ModoActivacionCarrera.Inactivo);
        var rige = new DateOnly(2027, 2, 1);
        var (ant, nue) = await Nombramientos(b, "PROF1", b.JornadaCompleta, "PROF1", b.JornadaMitad, rige);
        await Procesar(b, Mov(b, rige, ant, nue));
        await using var db = b.D.Admin();
        Assert.False(await db.Novedades.AnyAsync(n => n.PersonaId == b.PersonaId));
    }

    /// <summary>Repositorio que SIEMPRE lanza al cerrar: fuerza el catch real de ProcesarSeguroAsync.</summary>
    private sealed class RepoQueLanza : IReconocimientoRepositorio
    {
        public Task<ReconocimientoCarrera> CrearAsync(ReconocimientoCarrera r, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ReconocimientoCarrera>> PorPersonaAsync(long personaId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> ExisteReconocimientoLocalAsync(string t, long id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoRegistroReconocimiento> RegistrarLocalAsync(ReconocimientoCarrera r, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> CerrarAsync(long id, CausaCierre causa, DateOnly? ultimoDiaPago, CancellationToken ct) => throw new InvalidOperationException("fallo simulado");
    }

    [Fact]
    public async Task Un_fallo_real_de_la_revision_no_se_propaga_ni_deshace_el_cese()
    {
        var b = await Preparar("rpm-seguro");
        await using (var db0 = b.D.Admin())
        {
            db0.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, Puesto = "P", Clase = "PROF1", Jornada = "J", JornadaId = b.JornadaCompleta, Condicion = Condicion.Propiedad,
                VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db0.SaveChangesAsync();
        }
        var fecha = new DateOnly(2027, 2, 15);
        await using (var db = b.D.Admin())
        {
            var revision = new RevisionPorMovimiento(db, new RepoQueLanza(), new NotificacionRepositorio(db), new ResolutorDestinatarios(db), new RelojFijo());
            // (a) el servicio realmente lanza por el camino directo...
            await Assert.ThrowsAsync<InvalidOperationException>(() => revision.ProcesarAsync(
                new MovimientoPersonal(b.Inst, b.PersonaId, TipoMovimientoPersonal.Cese, fecha, null, null), default));
            // ...y por el camino real del cese NO se propaga.
            var (res, cese) = await new NombramientoRepositorio(db, revision).CesarAsync(b.Inst, null, b.PersonaId, "Renuncia", fecha, null);
            Assert.Equal(ResultadoCese.Cesada, res);
            Assert.NotNull(cese);
        }

        // (b) el cese ya committeado sigue intacto; los reconocimientos quedan sin tocar (la tx de la revision se revirtio).
        await using var chk = b.D.Admin();
        Assert.Equal(EstadoPersona.Pasivo, (await chk.Personas.AsNoTracking().SingleAsync(p => p.Id == b.PersonaId)).Estado);
        Assert.Equal(fecha, (await chk.Nombramientos.AsNoTracking().SingleAsync(n => n.PersonaId == b.PersonaId)).VigenciaHasta);
        Assert.Single(await chk.Ceses.AsNoTracking().Where(c => c.PersonaId == b.PersonaId).ToListAsync());
        Assert.Equal(2, await chk.Reconocimientos.CountAsync(r => r.PersonaId == b.PersonaId && r.Estado == EstadoReconocimiento.Vigente));
    }

    private sealed record IdDto(long Id);
    private sealed record PasoAlta(int Orden, long AprobadorPersonaId);
    private sealed record AccionAlta(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);

    /// <summary>
    /// E2E por el contenedor DI REAL (Program): propuesta + aprobacion del ultimo nivel por HTTP. Verifica a la vez el registro DI de
    /// IRevisionPorMovimiento (si faltara, el hook seria un no-op silencioso): se cierra el titulo requisito, nace la tarea y el cambio de
    /// jornada (proporcion tomada de la plaza destino) genera la novedad Cambio para el reconocimiento que sigue vigente.
    /// </summary>
    [Fact]
    public async Task E2E_AprobarAsync_real_dispara_la_revision_de_carrera()
    {
        var b = await Preparar("rpm-e2e");
        await ClaseConManual(b, "P2", "Licenciatura");
        long unidad, plaza, aprobadora;
        await using (var db = b.D.Admin())
        {
            var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = b.Inst, Codigo = "U-E2E", Nombre = "U" };
            db.Unidades.Add(u);
            var ap = new Persona
            {
                InstitucionId = b.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "6-6666-e2e", Nombre = "Ap", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(ap);
            await db.SaveChangesAsync();
            unidad = u.Id;
            aprobadora = ap.Id;
            var pl = new Gente360.Dominio.Plazas.Plaza
            {
                InstitucionId = b.Inst, Numero = "P-E2E", Clase = "P2", Jornada = "Medio tiempo", UnidadId = unidad, JornadaId = b.JornadaMitad,
                Condicion = Condicion.Propiedad, Estado = Gente360.Dominio.Plazas.EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(pl);
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, Puesto = "P", Clase = "P1", Jornada = "Tiempo completo", JornadaId = b.JornadaCompleta, UnidadId = unidad,
                Condicion = Condicion.Propiedad, VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            plaza = pl.Id;
        }
        var admin = b.D.Cliente(await b.D.Usuario(b.Inst, "adm@rpm-e2e.test", admin: true), b.Inst);
        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ar = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena " + sufijo });
        Assert.Equal(System.Net.HttpStatusCode.Created, ar.StatusCode);
        var aprob = (await ar.Content.ReadFromJsonAsync<IdDto>())!.Id;
        Assert.Equal(System.Net.HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos", new[] { new PasoAlta(1, aprobadora) })).StatusCode);
        var tr = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion", new { nombre = "Traslado " + sufijo, codigo = "TRA-" + sufijo, clase = "Ascenso", tipoAprobacionId = aprob });
        Assert.Equal(System.Net.HttpStatusCode.Created, tr.StatusCode);
        var tipo = (await tr.Content.ReadFromJsonAsync<IdDto>())!.Id;

        var efectiva = new DateOnly(2027, 1, 1);
        var proponente = b.D.Cliente(await b.D.Usuario(b.Inst, "prop@rpm-e2e.test", admin: true), b.Inst); // separacion de deberes: otro actor propone
        var prop = await proponente.PostAsJsonAsync("/acciones-personal",
            new AccionAlta(b.PersonaId, tipo, "Analista", "P2", unidad, "Medio tiempo", "Propiedad", efectiva, "AP-E2E-1", null, plaza));
        Assert.Equal(System.Net.HttpStatusCode.Created, prop.StatusCode);
        var solId = (await prop.Content.ReadFromJsonAsync<IdDto>())!.Id;
        var ra = await admin.PostAprobarAsync($"/acciones-personal/{solId}/aprobar");
        Assert.True(ra.StatusCode == System.Net.HttpStatusCode.OK, await ra.Content.ReadAsStringAsync());

        await using var chk = b.D.Admin();
        var lic = await chk.Reconocimientos.AsNoTracking().SingleAsync(r => r.Id == b.RecLicenciatura);
        Assert.Equal(CausaCierre.TituloRequisito, lic.CausaCierre);
        Assert.Equal(efectiva.AddDays(-1), lic.UltimoDiaPago);
        Assert.Single(await chk.Notificaciones.AsNoTracking().Where(n => n.InstitucionId == b.Inst && n.Tipo == RevisionPorMovimiento.TipoRevision).ToListAsync());
        var cambio = await chk.Novedades.AsNoTracking().SingleAsync(n => n.PersonaId == b.PersonaId && n.Tipo == TipoNovedad.Cambio);
        Assert.Equal(b.RecMaestria, cambio.ReconocimientoId);
        Assert.Equal(0.5m, cambio.Proporcion);
    }
}
