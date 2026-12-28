using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;

using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27.1: permisos, aislamiento y casos limite de lo que completa el tramite (jornadas, respaldos propios, mis solicitudes y bandeja de recursos).</summary>
public class CierreTramiteTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static MultipartFormDataContent Archivo(string nombre, params (string Campo, string Valor)[] campos)
    {
        var f = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF")), "archivo", nombre } };
        foreach (var (c, v) in campos) f.Add(new StringContent(v), c);
        return f;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, long? unidadId = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "ct-" + Guid.NewGuid().ToString("N")[..12], Nombre = "N", PrimerApellido = "A", UnidadId = unidadId,
            Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Nombramiento(DatosTenant d, long inst, long persona, string jornada, long? jornadaId = null, DateOnly? hasta = null)
    {
        await using var db = d.Admin();
        var n = new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = jornada, JornadaId = jornadaId, Condicion = Condicion.Propiedad,
            VigenciaDesde = new(2015, 1, 1), VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    private static async Task<long> Jornada(DatosTenant d, long inst, string codigo, decimal? proporcion)
    {
        await using var db = d.Admin();
        var j = new Jornada { InstitucionId = inst, Nombre = codigo, Codigo = codigo, Proporcion = proporcion };
        db.Jornadas.Add(j);
        await db.SaveChangesAsync();
        return j.Id;
    }

    private static async Task<long?> JornadaDe(DatosTenant d, long nombramiento)
    {
        await using var db = d.Admin();
        return await db.Nombramientos.Where(n => n.Id == nombramiento).Select(n => n.JornadaId).SingleAsync();
    }

    // ---------------- Jornadas ----------------

    [Fact]
    public async Task Jornada_sin_proporcion_queda_sin_confirmar_y_fuera_de_rango_se_rechaza()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ct-jorn");
        var c = d.Cliente(await d.Usuario(inst, "a@ct-jorn.test", permisos: ("asistencia", "configurar")), inst);
        object Alta(string codigo, decimal? p) => new { nombre = codigo, codigo, toleranciaEntradaMinutos = 0, toleranciaSalidaMinutos = 0, proporcion = p,
            dias = new[] { new { diaSemana = "Lunes", esLaborable = true, horaEntrada = "08:00:00", horaSalida = "16:00:00" } } };

        foreach (var malo in new[] { 0m, 1.5m, -1m, 0.12345m })
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/asistencia/config/jornadas", Alta("M" + malo, malo))).StatusCode);
        var j = await Json(await c.PostAsJsonAsync("/asistencia/config/jornadas", Alta("SIN", null)));
        Assert.Equal(JsonValueKind.Null, j.GetProperty("proporcion").ValueKind);

        var id = j.GetProperty("id").GetInt64();
        var cambio = await Json(await c.PutAsJsonAsync($"/asistencia/config/jornadas/{id}", Alta("SIN", 0.5m)));
        Assert.Equal(0.5m, cambio.GetProperty("proporcion").GetDecimal());
        // Editar el horario sin mencionar la proporcion no la borra.
        var otra = await Json(await c.PutAsJsonAsync($"/asistencia/config/jornadas/{id}", Alta("SIN", null)));
        Assert.Equal(0.5m, otra.GetProperty("proporcion").GetDecimal());
    }

    [Fact]
    public async Task Asignar_jornada_por_grupo_solo_toca_vigentes_sin_jornada_y_exige_proporcion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ct-grupo");
        var c = d.Cliente(await d.Usuario(inst, "a@ct-grupo.test", permisos: [("personas", "ver"), ("personas", "editar")]), inst);
        var completa = await Jornada(d, inst, "TC", 1m);
        var sinConfirmar = await Jornada(d, inst, "SC", null);
        var a = await Nombramiento(d, inst, await Persona(d, inst), "Completa");
        var ya = await Nombramiento(d, inst, await Persona(d, inst), "Completa", sinConfirmar);
        var vencido = await Nombramiento(d, inst, await Persona(d, inst), "Completa", hasta: new(2020, 1, 1));
        var otra = await Nombramiento(d, inst, await Persona(d, inst), "Media");

        var grupos = (await Json(await c.GetAsync("/nombramientos/sin-jornada"))).EnumerateArray().ToDictionary(g => g.GetProperty("texto").GetString()!, g => g.GetProperty("nombramientos").GetInt32());
        Assert.Equal((1, 1), (grupos["Completa"], grupos["Media"]));

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/nombramientos/asignar-jornada", new { texto = "Completa", jornadaId = sinConfirmar })).StatusCode);
        var r = await Json(await c.PostAsJsonAsync("/nombramientos/asignar-jornada", new { texto = "Completa", jornadaId = completa }));
        Assert.Equal(1, r.GetProperty("nombramientos").GetInt32());
        Assert.Equal((completa, sinConfirmar, (long?)null, (long?)null), (await JornadaDe(d, a), await JornadaDe(d, ya), await JornadaDe(d, vencido), await JornadaDe(d, otra)));
        await using var db = d.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "nombramientos_jornada_asignada" && b.EntidadId == completa.ToString()));
    }

    [Fact]
    public async Task Asignar_jornada_respeta_permiso_institucion_y_alcance()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ct-alc");
        var ajena = await d.Institucion("ct-alc-b");
        var completa = await Jornada(d, inst, "TC", 1m);
        var deOtra = await Jornada(d, ajena, "TC", 1m);
        long u1, u2;
        await using (var db = d.Admin())
        {
            var x = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "U1", Nombre = "U1" }; var y = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "U2", Nombre = "U2" };
            db.Unidades.AddRange(x, y);
            await db.SaveChangesAsync();
            (u1, u2) = (x.Id, y.Id);
        }
        var jefa = await Persona(d, inst, u1);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento { InstitucionId = inst, PersonaId = jefa, Puesto = "J", Clase = "C", Jornada = "X", JornadaId = completa, UnidadId = u1, Condicion = Condicion.Propiedad, VigenciaDesde = new(2015, 1, 1), FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var dentro = await Nombramiento(d, inst, await Persona(d, inst, u1), "Completa");
        var fuera = await Nombramiento(d, inst, await Persona(d, inst, u2), "Completa");
        var ajeno = await Nombramiento(d, ajena, await Persona(d, ajena), "Completa");

        var soloVer = d.Cliente(await d.Usuario(inst, "v@ct-alc.test", permisos: ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.GetAsync("/nombramientos/sin-jornada")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PostAsJsonAsync("/nombramientos/asignar-jornada", new { texto = "Completa", jornadaId = completa })).StatusCode);

        var c = d.Cliente(await d.UsuarioPoblacion(inst, "j@ct-alc.test", jefa, ("personas", "editar")), inst);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/nombramientos/asignar-jornada", new { texto = "Completa", jornadaId = deOtra })).StatusCode);
        var r = await c.PostAsJsonAsync("/nombramientos/asignar-jornada", new { texto = "Completa", jornadaId = completa });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal((completa, (long?)null, (long?)null), (await JornadaDe(d, dentro), await JornadaDe(d, fuera), await JornadaDe(d, ajeno)));
    }

    [Fact]
    public async Task Nombramiento_hereda_la_jornada_de_la_plaza_y_reclasificar_el_texto_la_suelta()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ct-plaza");
        var completa = await Jornada(d, inst, "TC", 1m);
        var c = d.Cliente(await d.Usuario(inst, "a@ct-plaza.test", admin: true), inst);
        var plaza = (await Json(await c.PostAsJsonAsync("/plazas", new { numero = "P-1", clase = "C", jornada = "Completa", condicion = "Propiedad", justificacion = "Alta", fecha = "2020-01-01", jornadaId = completa }))).GetProperty("id").GetInt64();
        var persona = await Persona(d, inst);

        var r = await c.PostAsJsonAsync($"/personas/{persona}/nombramientos", new { puesto = "P", clase = "C", jornada = "Completa", condicion = "Propiedad", vigenciaDesde = "2020-01-01", vigenciaHasta = "2021-01-01", plazaId = plaza });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(completa, (await Json(r)).GetProperty("jornadaId").GetInt64());

        async Task<long?> DePlaza() { await using var db = d.Admin(); return await db.Plazas.Where(p => p.Id == plaza).Select(p => p.JornadaId).SingleAsync(); }
        object Recl(string jornada) => new { clase = "C", jornada, condicion = "Propiedad", justificacion = "x" };
        Assert.True((await c.PostAsJsonAsync($"/plazas/{plaza}/reclasificar", Recl("Completa"))).IsSuccessStatusCode);
        Assert.Equal(completa, await DePlaza());
        Assert.True((await c.PostAsJsonAsync($"/plazas/{plaza}/reclasificar", Recl("Media"))).IsSuccessStatusCode);
        Assert.Null(await DePlaza());
    }

    [Fact]
    public async Task Proporcion_sin_confirmar_no_se_presume()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ct-prop");
        var sin = await Jornada(d, inst, "SC", null);
        var media = await Jornada(d, inst, "MT", 0.5m);
        await using var db = d.Admin();
        var plaza = new Plaza { InstitucionId = inst, Numero = "1", Clase = "C", Jornada = "M", JornadaId = media, Condicion = Condicion.Propiedad, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow };
        db.Plazas.Add(plaza);
        await db.SaveChangesAsync();
        Assert.Null(await ProporcionJornada.ResolverAsync(db, inst, new Nombramiento(), default));
        Assert.Null(await ProporcionJornada.ResolverAsync(db, inst, new Nombramiento { JornadaId = sin }, default));
        Assert.Equal(0.5m, await ProporcionJornada.ResolverAsync(db, inst, new Nombramiento { PlazaId = plaza.Id }, default));
        Assert.Null(await ProporcionJornada.ResolverAsync(db, inst, new Nombramiento { JornadaId = sin, PlazaId = plaza.Id }, default));
    }

    // ---------------- Respaldos propios ----------------

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Funcionario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await Persona(d, inst);
        return (d, inst, persona, d.Cliente(await d.UsuarioPoblacion(inst, $"f@{codigo}.test", persona), inst));
    }

    private static async Task<long> Curso(DatosTenant d, long inst, long persona, EstadoVerificacion estado = EstadoVerificacion.Pendiente)
    {
        await using var db = d.Admin();
        var c = new Capacitacion
        {
            InstitucionId = inst, PersonaId = persona, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Aprovechamiento, Horas = 40, FechaInicio = new(2025, 3, 1),
            Financiamiento = OrigenFinanciamiento.Propio, EstadoVerificacion = estado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Capacitaciones.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    [Fact]
    public async Task Respaldo_propio_ignora_lo_que_intente_fijar_el_cliente()
    {
        var (d, inst, persona, c) = await Funcionario("ct-resp");
        var curso = await Curso(d, inst, persona);
        var otra = await Persona(d, inst);

        var r = await c.PostAsync($"/me/atestados/capacitaciones/{curso}/documentos", Archivo("pago.pdf", ("clase", "comprobante"), ("confidencialidad", "reservado"),
            ("personaId", otra.ToString()), ("entidadTipo", "grados"), ("entidadId", "999"), ("tipoDocumentalId", "1")));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        await using var db = d.Admin();
        var doc = await db.Documentos.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal((persona, "capacitaciones", curso, "normal"), (doc.PersonaId, doc.EntidadTipo, doc.EntidadId, doc.Confidencialidad));
        Assert.Equal("comprobante-pago", await db.TiposDocumentales.Where(t => t.Id == doc.TipoDocumentalId).Select(t => t.Codigo).SingleAsync());
        var lista = (await Json(await c.GetAsync($"/me/atestados/capacitaciones/{curso}/documentos"))).EnumerateArray().Single();
        Assert.Equal("comprobante", lista.GetProperty("clase").GetString());
    }

    [Fact]
    public async Task Respaldo_en_atestado_ajeno_da_404_y_en_uno_verificado_409()
    {
        var (d, inst, persona, c) = await Funcionario("ct-ajeno");
        var ajeno = await Curso(d, inst, await Persona(d, inst));
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/atestados/capacitaciones/{ajeno}/documentos", Archivo("a.pdf", ("clase", "certificado")))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/me/atestados/capacitaciones/{ajeno}/documentos")).StatusCode);
        foreach (var estado in new[] { EstadoVerificacion.Verificado, EstadoVerificacion.EnRevision, EstadoVerificacion.Rechazado })
            Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/me/atestados/capacitaciones/{await Curso(d, inst, persona, estado)}/documentos", Archivo("a.pdf", ("clase", "certificado")))).StatusCode);
        var propio = await Curso(d, inst, persona);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/me/atestados/capacitaciones/{propio}/documentos", Archivo("a.exe", ("clase", "certificado")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/me/atestados/capacitaciones/{propio}/documentos", Archivo("a.pdf"))).StatusCode);
    }

    [Fact]
    public async Task Comprobante_de_otro_curso_no_sirve()
    {
        var (d, inst, persona, _) = await Funcionario("ct-cruz");
        var (a, b) = (await Curso(d, inst, persona), await Curso(d, inst, persona));
        await using var db = d.Admin();
        await ComprobantePruebas.SembrarAsync(db, inst, persona, a);
        Assert.Equal([a], await ComprobantesCarrera.CursosConComprobanteAsync(db, inst, persona, [a, b], default));
        Assert.Empty(await ComprobantesCarrera.CursosConComprobanteAsync(db, inst, await Persona(d, inst), [a, b], default));
    }

    // ---------------- Solicitudes y recursos ----------------

    private static async Task<long> Solicitud(DatosTenant d, long inst, long persona, EstadoSolicitud estado, long? curso = null, long? resolutor = null, long? analista = null)
    {
        await using var db = d.Admin();
        var s = new SolicitudCarrera
        {
            InstitucionId = inst, PersonaId = persona, Tipo = TipoSolicitud.Ajuste, FechaRecibo = DateTimeOffset.UtcNow, Estado = estado, ResolutorId = resolutor, ResponsableEstudioId = analista,
            MotivoDevolucion = estado == EstadoSolicitud.Devuelta ? "Corrija" : null, MotivoDenegacion = estado == EstadoSolicitud.Denegada ? "No procede" : null,
            FechaResolucion = estado == EstadoSolicitud.Denegada ? DateTimeOffset.UtcNow : null, PlazoRecurso = estado == EstadoSolicitud.Denegada ? new DateOnly(2027, 1, 5) : null,
        };
        db.Solicitudes.Add(s);
        await db.SaveChangesAsync();
        if (curso is { } c)
        {
            db.SolicitudesCarreraAtestados.Add(new SolicitudCarreraAtestado { InstitucionId = inst, SolicitudId = s.Id, AtestadoTipo = "Capacitacion", AtestadoId = c });
            await db.SaveChangesAsync();
        }
        return s.Id;
    }

    [Fact]
    public async Task Mis_solicitudes_solo_muestra_las_propias_y_sin_persona_da_409()
    {
        var (d, inst, persona, c) = await Funcionario("ct-mias");
        var mia = await Solicitud(d, inst, persona, EstadoSolicitud.Devuelta, await Curso(d, inst, persona, EstadoVerificacion.Verificado));
        var ajena = await Solicitud(d, inst, await Persona(d, inst), EstadoSolicitud.Recibida);

        var lista = (await Json(await c.GetAsync("/me/carrera/solicitudes"))).EnumerateArray().ToList();
        var s = Assert.Single(lista);
        Assert.Equal((mia, "Devuelta", "Corrija", "Curso"), (s.GetProperty("id").GetInt64(), s.GetProperty("estado").GetString(), s.GetProperty("motivoDevolucion").GetString(), s.GetProperty("atestados")[0].GetProperty("nombre").GetString()));
        Assert.Equal(JsonValueKind.Null, s.GetProperty("puntosOtorgados").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/me/carrera/solicitudes/{ajena}")).StatusCode);
        var sinPersona = d.Cliente(await d.Usuario(inst, "x@ct-mias.test"), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await sinPersona.GetAsync("/me/carrera/solicitudes")).StatusCode);
    }

    [Theory]
    [InlineData(EstadoSolicitud.Devuelta, HttpStatusCode.OK)]
    [InlineData(EstadoSolicitud.Recibida, HttpStatusCode.Conflict)]
    public async Task Un_atestado_verificado_solo_se_reabre_si_su_solicitud_fue_devuelta(EstadoSolicitud estado, HttpStatusCode esperado)
    {
        var (d, inst, persona, _) = await Funcionario("ct-reab-" + estado.ToString().ToLowerInvariant());
        var curso = await Curso(d, inst, persona, EstadoVerificacion.Verificado);
        await Solicitud(d, inst, persona, estado, curso);
        var v = d.Cliente(await d.Usuario(inst, $"v{estado}@ct-reab.test", permisos: [("personas", "ver"), ("atestados", "verificar")]), inst);
        Assert.Equal(esperado, (await v.PostAsJsonAsync($"/personas/{persona}/atestados/capacitaciones/{curso}/subsanacion", new { motivo = "Falta el comprobante" })).StatusCode);
    }

    [Fact]
    public async Task Resolutor_consulta_pero_no_calcula_ni_devuelve()
    {
        var (d, inst, persona, _) = await Funcionario("ct-cons");
        var sol = await Solicitud(d, inst, persona, EstadoSolicitud.EnEstudio, await Curso(d, inst, persona, EstadoVerificacion.Verificado));
        var r = d.Cliente(await d.Usuario(inst, "r@ct-cons.test", permisos: [("personas", "ver"), ("carrera", "resolver")]), inst);
        Assert.Equal(HttpStatusCode.OK, (await r.GetAsync("/carrera/solicitudes/bandeja")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await r.GetAsync($"/carrera/solicitudes/{sol}/estudio")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await r.PostAsJsonAsync($"/carrera/solicitudes/{sol}/estudio/calcular", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await r.PostAsJsonAsync($"/carrera/solicitudes/{sol}/devolver", new { motivo = "x" })).StatusCode);
        var nadie = d.Cliente(await d.Usuario(inst, "n@ct-cons.test", permisos: ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await nadie.GetAsync("/carrera/solicitudes/bandeja")).StatusCode);
    }

    [Fact]
    public async Task Bandeja_de_recursos_indica_quien_no_puede_resolver()
    {
        var (d, inst, persona, c) = await Funcionario("ct-rec");
        (string, string)[] permisos = [("personas", "ver"), ("carrera", "resolver")];
        var denego = await d.Usuario(inst, "d@ct-rec.test", permisos: permisos);
        var estudio = await d.Usuario(inst, "e@ct-rec.test", permisos: permisos);
        var libre = await d.Usuario(inst, "l@ct-rec.test", permisos: permisos);
        var sol = await Solicitud(d, inst, persona, EstadoSolicitud.Denegada, resolutor: denego, analista: estudio);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/carrera/solicitudes/{sol}/recurso", new { tipo = "Revocatoria", motivo = "Mi curso es afin." })).StatusCode);

        async Task<JsonElement> Fila(long usuario) => (await Json(await d.Cliente(usuario, inst).GetAsync("/carrera/recursos"))).EnumerateArray().Single();
        var f = await Fila(libre);
        Assert.Equal((true, "Mi curso es afin.", "No procede"), (f.GetProperty("puedeResolver").GetBoolean(), f.GetProperty("motivo").GetString(), f.GetProperty("motivoDenegacion").GetString()));
        Assert.False((await Fila(denego)).GetProperty("puedeResolver").GetBoolean());
        Assert.False((await Fila(estudio)).GetProperty("puedeResolver").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/carrera/recursos")).StatusCode);

        var id = f.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await d.Cliente(libre, inst).PostAsJsonAsync($"/carrera/recursos/{id}/resolver", new { resultado = "Rechazado", fundamento = "Se mantiene." })).StatusCode);
        Assert.Empty((await Json(await d.Cliente(libre, inst).GetAsync("/carrera/recursos"))).EnumerateArray());
        Assert.Single((await Json(await d.Cliente(libre, inst).GetAsync("/carrera/recursos?estado=resuelto"))).EnumerateArray());
        var mia = await Json(await c.GetAsync($"/me/carrera/solicitudes/{sol}"));
        Assert.Equal(("Rechazado", "Se mantiene."), (mia.GetProperty("recurso").GetProperty("resultado").GetString(), mia.GetProperty("recurso").GetProperty("fundamento").GetString()));
    }
}
