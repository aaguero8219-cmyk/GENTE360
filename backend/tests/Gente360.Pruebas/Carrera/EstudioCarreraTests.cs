using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.ManualPuestos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Carrera;

/// <summary>
/// Inc 27 Task 16: estudio y validacion de requisitos (GET /carrera/solicitudes/{id}/estudio, POST .../estudio/calcular) y la persistencia
/// de los atestados de la solicitud (tabla hija solicitud_carrera_atestado, resolucion T16-R2).
/// </summary>
public class EstudioCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AtestadoRef(string Tipo, long Id);
    private record Crear(string Tipo, List<AtestadoRef> Atestados);
    private record Creada(long Id);
    private record ItemDto(string Codigo, string Etiqueta, string Resultado, bool Legal, string Detalle, string? AtestadoTipo, long? AtestadoId);
    private record ExperienciaDto(decimal Puntos, string Norma);
    private record LineaDto(string AtestadoTipo, long AtestadoId, string Nombre, decimal Puntos, decimal HorasSobrantes, string? Causa);
    private record GlobalDto(string Decision, string Motivo);
    private record CalculoDto(List<LineaDto> Lineas, decimal PuntosNuevos, decimal MontoReferencia, GlobalDto Global);
    private record EstudioDto(long SolicitudId, string OrigenRequisitos, bool PuedeAprobar, List<string> Bloqueos, List<ItemDto> Items, ExperienciaDto Experiencia, CalculoDto? Calculo);
    private record JuicioIn(string Tipo, long Id, bool? Afin, string? Fundamento);
    private record RequisitoManoIn(string? GradoRequerido, List<string>? Capacitaciones, string? Fuente);
    private record CalcularIn(List<JuicioIn>? Juicios, RequisitoManoIn? RequisitoAMano);

    private record SimCurso(string Modalidad, decimal Horas, string? Nombre = null);
    private record SimGrado(string Nivel, string? Origen = null, bool? EsRequisitoDelPuesto = null, string? Nombre = null);
    private record SimIn(long? PersonaId, string? Tipo, DateOnly? FechaRecibo, List<SimCurso>? Cursos, List<SimGrado>? Grados);
    private record SimOut(decimal Puntos, List<SimLinea> Lineas);
    private record SimLinea(string AtestadoTipo, string Nombre, decimal Puntos, decimal HorasSobrantes);

    private static AtestadoRef At(string tipo, long id) => new(tipo, id);

    private sealed record Base(DatosTenant D, long Inst, long PersonaId, long ClaseId, long NivelMaestria, long NivelLicenciatura);

    private static async Task<Base> Preparar(PostgresFixture pg, string sufijo, decimal proporcion = 1m, Condicion condicion = Condicion.Propiedad,
        bool conCategoria = true, bool conEvaluacion = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("est-" + sufijo);
        await using var db = d.Admin();
        var cat = new CategoriaSalarial { InstitucionId = inst, CodigoCategoria = "C1", Tipo = TipoCategoriaSalarial.BaseMasPluses, MontoGlobal = 5_000_000m };
        db.CategoriasSalariales.Add(cat);
        await db.SaveChangesAsync();
        var clase = new ClasePuesto { InstitucionId = inst, Codigo = "PROF1", Nombre = "Profesional 1", CategoriaSalarialId = conCategoria ? cat.Id : null };
        var jornada = new Jornada { InstitucionId = inst, Nombre = "J", Codigo = "J", Proporcion = proporcion };
        var persona = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "est-" + sufijo, Nombre = "N", PrimerApellido = "A",
            Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.ClasesPuesto.Add(clase); db.Jornadas.Add(jornada); db.Personas.Add(persona);
        await db.SaveChangesAsync();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona.Id, Puesto = "Analista", Clase = "PROF1", Jornada = "J", JornadaId = jornada.Id, Condicion = condicion,
            VigenciaDesde = new(2015, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        });
        if (conEvaluacion)
            db.EvaluacionesAnuales.Add(new EvaluacionAnual { InstitucionId = inst, PersonaId = persona.Id, Anio = DateTime.UtcNow.AddHours(-6).Year - 1, Calificacion = CalificacionEvaluacion.Excelente, Fuente = "RH" });
        db.SalariosReferencia.Add(new SalarioReferencia { InstitucionId = inst, PersonaId = persona.Id, SalarioCompuestoTotal = 1_000_000m, FechaCorte = DateOnly.FromDateTime(DateTime.UtcNow), Fuente = "planilla" });
        db.ValoresPuntoCarrera.Add(new ValorPuntoCarrera { InstitucionId = inst, Monto = 2273m, Resolucion = "R", VigenteDesde = new(2000, 1, 1) });
        foreach (var (tipo, puntos, horas) in new (string, decimal?, decimal?)[] { ("Aprovechamiento", null, 40m), ("Participacion", null, 80m), ("Maestria", 10m, null), ("Licenciatura", 5m, null), ("LicenciaturaIndependiente", 8m, null), ("Bachillerato", 3m, null) })
            db.ReglasCarrera.Add(new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.AutoridadPresupuestaria, TipoAtestado = tipo, PuntosPorUnidad = puntos, HorasPorPunto = horas, MaxPuntosPorActividad = horas is null ? null : 5m, AniosVigencia = 5, Norma = "Decreto 42945-H", VigenteDesde = new(2000, 1, 1) });
        await db.SaveChangesAsync();
        var maestria = await db.NivelesAcademicos.Where(n => n.Nombre.StartsWith("Maestr")).Select(n => n.Id).FirstAsync();
        var licenciatura = await db.NivelesAcademicos.Where(n => n.Nombre == "Licenciatura").Select(n => n.Id).FirstAsync();
        return new Base(d, inst, persona.Id, clase.Id, maestria, licenciatura);
    }

    private static async Task<long> Grado(Base b, long nivelId, string titulo, OrigenLicenciatura? origen = null, DateOnly? obtencion = null)
    {
        await using var db = b.D.Admin();
        var edu = new InstitucionEducativa { Nombre = "Edu " + Guid.NewGuid().ToString("N") };
        db.InstitucionesEducativas.Add(edu);
        await db.SaveChangesAsync();
        var g = new GradoAcademico
        {
            InstitucionId = b.Inst, PersonaId = b.PersonaId, EstadoVerificacion = EstadoVerificacion.Verificado, NivelAcademicoId = nivelId, InstitucionEducativaId = edu.Id,
            Carrera = "X", Titulo = titulo, FechaObtencion = obtencion ?? new(2020, 1, 1), NumeroTituloRegistro = "1", OrigenLicenciatura = origen, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.GradosAcademicos.Add(g);
        await db.SaveChangesAsync();
        return g.Id;
    }

    private static async Task<long> Bachillerato(Base b, DateOnly obtencion)
    {
        await using var db = b.D.Admin();
        var nivel = await db.NivelesAcademicos.Where(n => n.Nombre.StartsWith("Bachiller")).Select(n => n.Id).FirstAsync();
        return await Grado(b, nivel, "Bachillerato", null, obtencion);
    }

    private static async Task<long> Curso(Base b, decimal horas, ModalidadCapacitacion mod, OrigenFinanciamiento fin = OrigenFinanciamiento.Propio, string nombre = "Curso", DateOnly? inicio = null)
    {
        await using var db = b.D.Admin();
        var c = new Capacitacion
        {
            InstitucionId = b.Inst, PersonaId = b.PersonaId, Nombre = nombre, Modalidad = mod, Horas = horas, FechaInicio = inicio ?? new(2025, 3, 1), Financiamiento = fin,
            EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Capacitaciones.Add(c);
        await db.SaveChangesAsync();
        if (fin == OrigenFinanciamiento.Propio) await ComprobantePruebas.SembrarAsync(db, b.Inst, b.PersonaId, c.Id);
        return c.Id;
    }

    private static async Task ManualVigente(Base b, string gradoNombre, params string[] capacitaciones)
    {
        await using var db = b.D.Admin();
        var grado = new CatalogoGradoAcademico { InstitucionId = b.Inst, Nombre = gradoNombre, TipoCategoria = TipoCategoriaGrado.Profesional };
        db.CatalogoGradosAcademicos.Add(grado);
        await db.SaveChangesAsync();
        // Una version anterior inhabilitada con otro grado: el evaluador debe usar SOLO la vigente.
        db.DescripcionesPuesto.Add(Descripcion(b, 1, EstadoDescripcionPuesto.Inhabilitada, null));
        var v = Descripcion(b, 2, EstadoDescripcionPuesto.Vigente, grado.Id);
        db.DescripcionesPuesto.Add(v);
        await db.SaveChangesAsync();
        var orden = 1;
        foreach (var c in capacitaciones)
            db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = b.Inst, DescripcionPuestoId = v.Id, Tipo = TipoItemDescripcion.Capacitacion, Orden = orden++, Texto = c });
        await db.SaveChangesAsync();
    }

    private static DescripcionPuesto Descripcion(Base b, int version, EstadoDescripcionPuesto estado, long? gradoId) => new()
    {
        InstitucionId = b.Inst, ClasePuestoId = b.ClaseId, Version = version, Estado = estado, CodigoClase = "PROF1", Proposito = "p", ResultadosEsperados = "r",
        ImpactoGestion = "i", RelacionesTrabajo = "t", ActivosEquipoMateriales = "a", IndependenciaFuncional = "f", MedioAmbiente = "m", PersonalACargo = "0",
        CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow, CatalogoGradoAcademicoId = gradoId,
    };

    private static async Task<long> Solicitar(Base b, params AtestadoRef[] atestados)
    {
        var cli = b.D.Cliente(await b.D.UsuarioPoblacion(b.Inst, $"u{Guid.NewGuid():N}@est.test", b.PersonaId), b.Inst);
        var r = await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [.. atestados]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Creada>())!.Id;
    }

    private static async Task<HttpClient> Gestor(Base b) =>
        b.D.Cliente(await b.D.Usuario(b.Inst, $"g{Guid.NewGuid():N}@est.test", false, ("personas", "ver"), ("carrera", "gestionar")), b.Inst);

    private static ItemDto Item(EstudioDto e, string codigo, long? atestadoId = null) => e.Items.Single(i => i.Codigo == codigo && i.AtestadoId == atestadoId);

    [Fact]
    public async Task Solicitud_persiste_sus_atestados_en_la_tabla_hija_y_el_estudio_los_lee()
    {
        var b = await Preparar(pg, "persiste");
        var grado = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var curso = await Curso(b, 40, ModalidadCapacitacion.Aprovechamiento);
        var id = await Solicitar(b, At("GradoAcademico", grado), At("Capacitacion", curso));

        await using var db = b.D.Admin();
        var filas = await db.SolicitudesCarreraAtestados.Where(a => a.SolicitudId == id).ToListAsync();
        Assert.Equal(2, filas.Count);
        Assert.All(filas, f => Assert.Equal(b.Inst, f.InstitucionId));
        Assert.Contains(filas, f => f.AtestadoTipo == "GradoAcademico" && f.AtestadoId == grado);
        Assert.Contains(filas, f => f.AtestadoTipo == "Capacitacion" && f.AtestadoId == curso);

        var e = (await (await Gestor(b)).GetFromJsonAsync<EstudioDto>($"/carrera/solicitudes/{id}/estudio"))!;
        Assert.Equal(id, e.SolicitudId);
        Assert.Contains(e.Items, i => i.AtestadoTipo == "GradoAcademico" && i.AtestadoId == grado);
        Assert.Contains(e.Items, i => i.AtestadoTipo == "Capacitacion" && i.AtestadoId == curso);
    }

    [Fact]
    public async Task Estudio_muestra_semaforo_por_requisito()
    {
        var b = await Preparar(pg, "semaforo");
        await Bachillerato(b, new(2012, 1, 1));
        var grado = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var curso = await Curso(b, 130, ModalidadCapacitacion.Aprovechamiento);
        var id = await Solicitar(b, At("GradoAcademico", grado), At("Capacitacion", curso));

        var e = (await (await Gestor(b)).GetFromJsonAsync<EstudioDto>($"/carrera/solicitudes/{id}/estudio"))!;

        foreach (var codigo in new[] { "EsquemaSalarial", "Puesto", "Jornada", "Evaluacion" }) Assert.Contains(e.Items, i => i.Codigo == codigo && i.AtestadoId is null);
        foreach (var codigo in new[] { "TituloRequisito", "ReconocimientoUnico", "Afinidad" }) Assert.Contains(e.Items, i => i.Codigo == codigo && i.AtestadoId == grado);
        foreach (var codigo in new[] { "TituloRequisito", "Financiamiento", "FechaCurso", "ReconocimientoUnico", "Afinidad" }) Assert.Contains(e.Items, i => i.Codigo == codigo && i.AtestadoId == curso);
        Assert.All(e.Items, i => Assert.Contains(i.Resultado, new[] { "Cumple", "NoCumple", "PorRevisar" }));
        Assert.Equal("Cumple", Item(e, "Jornada").Resultado);
        Assert.Equal("Cumple", Item(e, "Puesto").Resultado);
        Assert.Equal("Cumple", Item(e, "Evaluacion").Resultado);
        Assert.Equal("Cumple", Item(e, "Financiamiento", curso).Resultado);
        Assert.Equal("Cumple", Item(e, "FechaCurso", curso).Resultado);
        Assert.Equal("Cumple", Item(e, "ReconocimientoUnico", grado).Resultado);
        Assert.Equal("PorRevisar", Item(e, "Afinidad", grado).Resultado);
        Assert.Null(e.Calculo); // el GET no calcula puntos
    }

    [Fact]
    public async Task Jornada_menor_a_medio_tiempo_es_requisito_legal_incumplido_que_impide_aprobar()
    {
        var b = await Preparar(pg, "legal", proporcion: 0.25m);
        var grado = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var id = await Solicitar(b, At("GradoAcademico", grado));
        var e = (await (await Gestor(b)).GetFromJsonAsync<EstudioDto>($"/carrera/solicitudes/{id}/estudio"))!;

        var j = Item(e, "Jornada");
        Assert.Equal("NoCumple", j.Resultado);
        Assert.True(j.Legal);
        Assert.False(e.PuedeAprobar);
        Assert.NotEmpty(e.Bloqueos);
    }

    [Fact]
    public async Task Clase_con_manual_vigente_compara_atestados_con_requisitos()
    {
        var b = await Preparar(pg, "manual");
        await ManualVigente(b, "Licenciatura en Administraci\u00f3n", "Excel avanzado");
        var lic = await Grado(b, b.NivelLicenciatura, "Licenciatura en Administracion", OrigenLicenciatura.DerivaDelBachillerato);
        var mae = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var curso = await Curso(b, 40, ModalidadCapacitacion.Aprovechamiento, nombre: "Curso de Excel avanzado");
        var otro = await Curso(b, 40, ModalidadCapacitacion.Participacion, nombre: "Liderazgo");
        var id = await Solicitar(b, At("GradoAcademico", lic), At("GradoAcademico", mae), At("Capacitacion", curso), At("Capacitacion", otro));

        var e = (await (await Gestor(b)).GetFromJsonAsync<EstudioDto>($"/carrera/solicitudes/{id}/estudio"))!;

        Assert.Equal("ManualVigente", e.OrigenRequisitos);
        Assert.Equal("NoCumple", Item(e, "TituloRequisito", lic).Resultado);
        Assert.Equal("Cumple", Item(e, "TituloRequisito", mae).Resultado);
        Assert.Equal("NoCumple", Item(e, "TituloRequisito", curso).Resultado);
        Assert.Equal("Cumple", Item(e, "TituloRequisito", otro).Resultado);
    }

    [Fact]
    public async Task Clase_sin_manual_pide_requisito_a_mano()
    {
        var b = await Preparar(pg, "sinmanual");
        var mae = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var id = await Solicitar(b, At("GradoAcademico", mae));
        var gestor = await Gestor(b);

        var e = (await gestor.GetFromJsonAsync<EstudioDto>($"/carrera/solicitudes/{id}/estudio"))!;
        Assert.Equal("SinDefinir", e.OrigenRequisitos);
        Assert.Equal("PorRevisar", Item(e, "TituloRequisito", mae).Resultado);
        Assert.False(e.PuedeAprobar);

        // A mano: el analista indica el requisito y su fuente.
        var r = await gestor.PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular",
            new CalcularIn(null, new RequisitoManoIn("Maestria", [], "Oficio RH-12-2026")));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var c = (await r.Content.ReadFromJsonAsync<EstudioDto>())!;
        Assert.Equal("IndicadoAMano", c.OrigenRequisitos);
        Assert.Equal("NoCumple", Item(c, "TituloRequisito", mae).Resultado);
        Assert.Contains("Oficio RH-12-2026", Item(c, "TituloRequisito", mae).Detalle);
    }

    [Fact]
    public async Task Calcular_puntua_solo_lo_elegible_y_exige_fundamento_de_afinidad()
    {
        var b = await Preparar(pg, "calcular");
        await Bachillerato(b, new(2012, 1, 1));
        await ManualVigente(b, "Licenciatura en Administraci\u00f3n");
        var mae = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var curso = await Curso(b, 130, ModalidadCapacitacion.Aprovechamiento);
        var id = await Solicitar(b, At("GradoAcademico", mae), At("Capacitacion", curso));
        var gestor = await Gestor(b);

        // Sin juicios de afinidad nada es elegible: 0 puntos.
        var sin = (await (await gestor.PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular", new CalcularIn(null, null))).Content.ReadFromJsonAsync<EstudioDto>())!;
        Assert.Equal(0m, sin.Calculo!.PuntosNuevos);
        Assert.All(sin.Calculo.Lineas, l => Assert.False(string.IsNullOrWhiteSpace(l.Causa)));

        var juicios = new List<JuicioIn>
        {
            new("GradoAcademico", mae, true, "Af\u00edn a las funciones de gesti\u00f3n financiera del puesto."),
            new("Capacitacion", curso, true, "Capacitaci\u00f3n directamente relacionada con el puesto."),
        };
        var ok = (await (await gestor.PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular", new CalcularIn(juicios, null))).Content.ReadFromJsonAsync<EstudioDto>())!;
        Assert.Equal(13m, ok.Calculo!.PuntosNuevos); // maestria 10 + 130 h aprovechamiento = 3 puntos
        Assert.Equal(10m, ok.Calculo.Lineas.Single(l => l.AtestadoTipo == "GradoAcademico").Puntos);
        var lc = ok.Calculo.Lineas.Single(l => l.AtestadoTipo == "Capacitacion");
        Assert.Equal(3m, lc.Puntos);
        Assert.Equal(10m, lc.HorasSobrantes);
        Assert.Equal(13m * 2273m, ok.Calculo.MontoReferencia);
        Assert.Equal("Permite", ok.Calculo.Global.Decision);
        Assert.Equal(0m, ok.Experiencia.Puntos);
        Assert.False(string.IsNullOrWhiteSpace(ok.Experiencia.Norma));
    }

    [Fact]
    public async Task Titulo_requisito_queda_excluido_del_calculo_con_causa()
    {
        var b = await Preparar(pg, "excluido");
        await ManualVigente(b, "Licenciatura en Administraci\u00f3n");
        var lic = await Grado(b, b.NivelLicenciatura, "Licenciatura", OrigenLicenciatura.DerivaDelBachillerato);
        var id = await Solicitar(b, At("GradoAcademico", lic));
        var juicios = new List<JuicioIn> { new("GradoAcademico", lic, true, "Afin.") };
        var c = (await (await (await Gestor(b)).PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular", new CalcularIn(juicios, null))).Content.ReadFromJsonAsync<EstudioDto>())!;
        var l = Assert.Single(c.Calculo!.Lineas);
        Assert.Equal(0m, l.Puntos);
        Assert.Contains("requisito", l.Causa!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Salario_compuesto_igual_al_global_se_marca_en_el_esquema_salarial()
    {
        var b = await Preparar(pg, "global");
        await using (var db = b.D.Admin())
        {
            var cat = await db.CategoriasSalariales.SingleAsync(c => c.InstitucionId == b.Inst);
            db.SalariosReferencia.Add(new SalarioReferencia { InstitucionId = b.Inst, PersonaId = b.PersonaId, SalarioCompuestoTotal = cat.MontoGlobal!.Value, FechaCorte = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1), Fuente = "planilla" });
            await db.SaveChangesAsync();
        }
        var mae = await Grado(b, b.NivelMaestria, "Maestria");
        var id = await Solicitar(b, At("GradoAcademico", mae));
        var e = (await (await Gestor(b)).GetFromJsonAsync<EstudioDto>($"/carrera/solicitudes/{id}/estudio"))!;
        Assert.Equal("NoCumple", Item(e, "EsquemaSalarial").Resultado);
        Assert.False(e.PuedeAprobar);
    }

    [Fact]
    public async Task Estudio_exige_carrera_gestionar_y_alcance_de_poblacion()
    {
        var b = await Preparar(pg, "alcance");
        var mae = await Grado(b, b.NivelMaestria, "Maestria");
        var id = await Solicitar(b, At("GradoAcademico", mae));

        var sinPermiso = b.D.Cliente(await b.D.Usuario(b.Inst, "n@est-alcance.test", false, ("carrera", "ver")), b.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/carrera/solicitudes/{id}/estudio")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular", new CalcularIn(null, null))).StatusCode);

        // Gestor sin alcance total (poblacion): la persona no esta en su unidad => 404 (no revela existencia).
        long ajena;
        await using (var db = b.D.Admin())
        {
            var u = new UnidadEntidad { InstitucionId = b.Inst, Codigo = "UX", Nombre = "UX" };
            db.Unidades.Add(u);
            await db.SaveChangesAsync();
            var jefe = new Persona { InstitucionId = b.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "jefe-est", Nombre = "J", PrimerApellido = "A", UnidadId = u.Id, Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow };
            db.Personas.Add(jefe);
            await db.SaveChangesAsync();
            db.Nombramientos.Add(new Nombramiento { InstitucionId = b.Inst, PersonaId = jefe.Id, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad, UnidadId = u.Id, VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            ajena = jefe.Id;
        }
        var acotado = b.D.Cliente(await b.D.UsuarioPoblacion(b.Inst, "a@est-alcance.test", ajena, ("personas", "ver"), ("carrera", "gestionar")), b.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.GetAsync($"/carrera/solicitudes/{id}/estudio")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular", new CalcularIn(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await Gestor(b)).GetAsync("/carrera/solicitudes/999999/estudio")).StatusCode);
    }

    [Fact]
    public async Task Atestados_de_la_solicitud_no_se_fugan_entre_instituciones()
    {
        var a = await Preparar(pg, "fuga-a");
        var b = await Preparar(pg, "fuga-b");
        var gb = await Grado(b, b.NivelMaestria, "Maestria B");
        var idB = await Solicitar(b, At("GradoAcademico", gb));
        var ga = await Grado(a, a.NivelMaestria, "Maestria A");
        await Solicitar(a, At("GradoAcademico", ga));

        // RLS: el rol de la app en el contexto de A no ve los atestados de B (control positivo: B si ve los suyos).
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a.Inst }))
        {
            var filas = await dbA.SolicitudesCarreraAtestados.AsNoTracking().ToListAsync();
            Assert.NotEmpty(filas);
            Assert.DoesNotContain(filas, f => f.SolicitudId == idB);
        }
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b.Inst }))
            Assert.Contains(await dbB.SolicitudesCarreraAtestados.AsNoTracking().ToListAsync(), f => f.SolicitudId == idB);

        // El gestor de A no accede al estudio de la solicitud de B.
        Assert.Equal(HttpStatusCode.NotFound, (await (await Gestor(a)).GetAsync($"/carrera/solicitudes/{idB}/estudio")).StatusCode);
    }

    [Fact]
    public async Task Simulador_da_los_mismos_puntos_que_el_estudio_real_para_los_mismos_atestados()
    {
        // Guarda anti-deriva (T24): el simulador y el estudio comparten PuntuacionCarrera; cursos encadenados + maestria.
        var b = await Preparar(pg, "paridad");
        await Bachillerato(b, new(2012, 1, 1));
        await ManualVigente(b, "Licenciatura en Administraci\u00f3n");
        var mae = await Grado(b, b.NivelMaestria, "Maestria en Finanzas");
        var c1 = await Curso(b, 50, ModalidadCapacitacion.Aprovechamiento, nombre: "C1", inicio: new(2025, 1, 1));
        var c2 = await Curso(b, 70, ModalidadCapacitacion.Aprovechamiento, nombre: "C2", inicio: new(2025, 2, 1));
        var id = await Solicitar(b, At("GradoAcademico", mae), At("Capacitacion", c1), At("Capacitacion", c2));
        var juicios = new List<JuicioIn> { new("GradoAcademico", mae, true, "Af\u00edn al puesto."), new("Capacitacion", c1, true, "Af\u00edn al puesto."), new("Capacitacion", c2, true, "Af\u00edn al puesto.") };
        var real = (await (await (await Gestor(b)).PostAsJsonAsync($"/carrera/solicitudes/{id}/estudio/calcular", new CalcularIn(juicios, null))).Content.ReadFromJsonAsync<EstudioDto>())!;

        var cli = b.D.Cliente(await b.D.UsuarioPoblacion(b.Inst, $"p{Guid.NewGuid():N}@est.test", b.PersonaId), b.Inst);
        var sim = (await (await cli.PostAsJsonAsync("/carrera/simular", new SimIn(null, null, null,
            [new SimCurso("Aprovechamiento", 50, "C1"), new SimCurso("Aprovechamiento", 70, "C2")], [new SimGrado("Maestr\u00eda", null, null, "Maestria en Finanzas")]))).Content.ReadFromJsonAsync<SimOut>())!;

        Assert.Equal(13m, real.Calculo!.PuntosNuevos); // 10 + 1 + 2
        Assert.Equal(real.Calculo.PuntosNuevos, sim.Puntos);
        Assert.Equal(real.Calculo.Lineas.Select(l => (l.Nombre, l.Puntos, l.HorasSobrantes)), sim.Lineas.Select(l => (l.Nombre, l.Puntos, l.HorasSobrantes)).OrderBy(x => real.Calculo.Lineas.FindIndex(l => l.Nombre == x.Nombre)));
    }
}
