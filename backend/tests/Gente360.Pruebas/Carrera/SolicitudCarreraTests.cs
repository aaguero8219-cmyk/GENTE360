using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 13: solicitud de reconocimiento (crear desde Mi expediente y bandeja de TH).</summary>
public class SolicitudCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AtestadoRef(string Tipo, long Id);
    private record Crear(string Tipo, List<AtestadoRef> Atestados);
    private record Creada(long Id, string Numero, string Estado, DateTimeOffset FechaRecibo, DateOnly RigeEstimado);
    private record FilaBandeja(long Id, string Numero, long PersonaId, string Persona, string Tipo, string Estado, DateTimeOffset FechaRecibo);

    private static async Task<long> Unidad(DatosTenant d, long inst, string cod)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = cod, Nombre = "Unidad " + cod };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string num, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = num, Nombre = "N" + num, PrimerApellido = "A",
            UnidadId = unidad, Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Curso(DatosTenant d, long inst, long persona, EstadoVerificacion estado = EstadoVerificacion.Verificado)
    {
        await using var db = d.Admin();
        var c = new Capacitacion { InstitucionId = inst, PersonaId = persona, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Participacion, Horas = 8, FechaInicio = new(2026, 1, 1), EstadoVerificacion = estado, FechaCreacion = DateTimeOffset.UtcNow };
        db.Capacitaciones.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private static async Task Reconocer(DatosTenant d, long inst, long persona, long cursoId)
    {
        await using var db = d.Admin();
        var regla = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Participacion", HorasPorPunto = 8, Norma = "N", VigenteDesde = new(2000, 1, 1) };
        db.ReglasCarrera.Add(regla);
        await db.SaveChangesAsync();
        db.Reconocimientos.Add(new ReconocimientoCarrera
        {
            InstitucionId = inst, PersonaId = persona, AtestadoTipo = "Capacitacion", AtestadoId = cursoId, Origen = OrigenReconocimiento.Local,
            Puntos = 1, Rige = new(2024, 1, 1), UltimoDiaPago = new(2028, 12, 31), ReglaAplicadaId = regla.Id, ValorPuntoSnapshot = 1000m, Estado = EstadoReconocimiento.Vigente,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Solicitud_solo_atestados_verificados_sin_reconocimiento_previo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-val");
        var p = await Persona(d, inst, "1-1", null);
        var otra = await Persona(d, inst, "1-2", null);
        var bueno = await Curso(d, inst, p);
        var pendiente = await Curso(d, inst, p, EstadoVerificacion.Pendiente);
        var reconocido = await Curso(d, inst, p);
        await Reconocer(d, inst, p, reconocido);
        var ajeno = await Curso(d, inst, otra);
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sc-val.test", p), inst);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", pendiente)]))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", reconocido)]))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", ajeno)]))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", []))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", bueno)]))).StatusCode);
        await using var db = d.Admin();
        Assert.Equal(1, await db.Solicitudes.CountAsync(s => s.InstitucionId == inst));
        // T16-R2: los atestados elegidos quedan persistidos en la tabla hija (solo el de la solicitud aceptada; las rechazadas no dejan huerfanos).
        var hija = Assert.Single(await db.SolicitudesCarreraAtestados.Where(a => a.InstitucionId == inst).ToListAsync());
        Assert.Equal(("Capacitacion", bueno), (hija.AtestadoTipo, hija.AtestadoId));
    }

    [Fact]
    public async Task Solicitud_devuelve_numero_fecha_hora_recibo_y_rige_estimado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-rec");
        var p = await Persona(d, inst, "2-1", null);
        var c = await Curso(d, inst, p);
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sc-rec.test", p), inst);
        var antes = DateTimeOffset.UtcNow.AddMinutes(-1);

        var r = await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", c)]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<Creada>())!;

        Assert.False(string.IsNullOrWhiteSpace(s.Numero));
        Assert.Equal("Recibida", s.Estado);
        Assert.True(s.FechaRecibo >= antes && s.FechaRecibo <= DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(TimeSpan.FromHours(-6), s.FechaRecibo.Offset); // hora de Costa Rica
        var recibo = DateOnly.FromDateTime(s.FechaRecibo.DateTime);
        Assert.Equal(CalculadoraFechasCarrera.RigeAjuste(recibo), s.RigeEstimado);
        var ing = (await (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ingreso", [new("Capacitacion", c)]))).Content.ReadFromJsonAsync<Creada>())!;
        Assert.Equal(CalculadoraFechasCarrera.RigeIngreso(recibo), ing.RigeEstimado);
    }

    [Fact]
    public async Task Solicitud_bandeja_acotada_por_poblacion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sc-ban");
        var propia = await Unidad(d, inst, "UP");
        var ajena = await Unidad(d, inst, "UA");
        var jefe = await Persona(d, inst, "3-1", propia);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento { InstitucionId = inst, PersonaId = jefe, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad, UnidadId = propia, VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var enAlcance = await Persona(d, inst, "3-2", propia);
        var fuera = await Persona(d, inst, "3-3", ajena);
        foreach (var p in new[] { enAlcance, fuera })
        {
            var c = await Curso(d, inst, p);
            var cli = d.Cliente(await d.UsuarioPoblacion(inst, $"u{p}@sc-ban.test", p), inst);
            Assert.Equal(HttpStatusCode.Created, (await cli.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", c)]))).StatusCode);
        }

        var acotado = d.Cliente(await d.UsuarioPoblacion(inst, "j@sc-ban.test", jefe, ("personas", "ver"), ("carrera", "gestionar")), inst);
        var filas = (await acotado.GetFromJsonAsync<List<FilaBandeja>>("/carrera/solicitudes/bandeja"))!;
        Assert.Equal(enAlcance, Assert.Single(filas).PersonaId);

        var total = d.Cliente(await d.Usuario(inst, "t@sc-ban.test", false, ("personas", "ver"), ("carrera", "gestionar")), inst);
        Assert.Equal(2, (await total.GetFromJsonAsync<List<FilaBandeja>>("/carrera/solicitudes/bandeja"))!.Count);

        // Con solo carrera.ver (quien aprueba pasos) la bandeja responde, pero vacia: no participa en ninguna solicitud.
        var soloVer = d.Cliente(await d.Usuario(inst, "v@sc-ban.test", false, ("personas", "ver"), ("carrera", "ver")), inst);
        Assert.Empty((await soloVer.GetFromJsonAsync<List<FilaBandeja>>("/carrera/solicitudes/bandeja"))!);

        var sinPermiso = d.Cliente(await d.Usuario(inst, "n@sc-ban.test", false, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync("/carrera/solicitudes/bandeja")).StatusCode);
    }

    [Fact]
    public async Task Solicitud_no_se_fuga_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("sc-fuga-a");
        var b = await d.Institucion("sc-fuga-b");
        var pa = await Persona(d, a, "4-1", null);
        var pb = await Persona(d, b, "4-2", null);
        var cb = await Curso(d, b, pb);
        var cliB = d.Cliente(await d.UsuarioPoblacion(b, "u@sc-fuga-b.test", pb), b);
        Assert.Equal(HttpStatusCode.Created, (await cliB.PostAsJsonAsync("/carrera/solicitudes", new Crear("Ajuste", [new("Capacitacion", cb)]))).StatusCode);
        var gestorA = d.Cliente(await d.Usuario(a, "g@sc-fuga-a.test", false, ("personas", "ver"), ("carrera", "gestionar")), a);

        Assert.Empty((await gestorA.GetFromJsonAsync<List<FilaBandeja>>("/carrera/solicitudes/bandeja"))!);
        // RLS: el rol de la app en el contexto de A no ve la fila de B (control positivo: B si ve la suya).
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a })) Assert.Empty(await dbA.Solicitudes.AsNoTracking().ToListAsync());
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b })) Assert.Single(await dbB.Solicitudes.AsNoTracking().ToListAsync());
        Assert.NotEqual(pa, pb);
    }
}
