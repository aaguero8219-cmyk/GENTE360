using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 12a: lecturas de carrera (Mi carrera por persona y reportes de institucion).</summary>
public class ConsultaCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Linea(long Id, string Tipo, string Origen, decimal Puntos, decimal Monto, DateOnly Rige, DateOnly? UltimoDiaPago, string Estado, bool SinVencimiento);
    private record Saldo(string Modalidad, decimal HorasRecibidas, decimal HorasUsadas, decimal HorasDisponibles, decimal HorasPerdidas);
    private record MiCarrera(long PersonaId, decimal PuntosVigentes, decimal MontoReferenciaMensual, DateOnly? ProximoVencimiento, List<Saldo> SaldoHoras, List<Linea> LineaTiempo);
    private record FilaVigencia(long ReconocimientoId, long PersonaId, string Persona, long? UnidadId, string? Unidad, string Tipo, decimal Puntos, decimal Monto, DateOnly Rige, DateOnly? UltimoDiaPago, bool SinVencimiento);
    private record Vigencia(DateOnly Fecha, decimal TotalPuntos, decimal TotalMonto, List<FilaVigencia> Filas);
    private record GrupoVenc(string Mes, long? UnidadId, string? Unidad, string Tipo, int Cantidad, decimal Puntos, decimal Monto);
    private record Vencimientos(DateOnly Desde, DateOnly Hasta, decimal TotalMonto, List<GrupoVenc> Grupos);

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

    private static async Task<long> Regla(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2000, 1, 1) };
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        return r.Id;
    }

    private static async Task<long> Rec(DatosTenant d, long inst, long persona, long regla, decimal puntos, DateOnly rige, DateOnly? ultimo,
        string tipo = "GradoAcademico", EstadoReconocimiento estado = EstadoReconocimiento.Vigente, bool sinVenc = false, decimal valorPunto = 1500m)
    {
        await using var db = d.Admin();
        var r = new ReconocimientoCarrera
        {
            InstitucionId = inst, PersonaId = persona, AtestadoTipo = tipo, AtestadoId = Random.Shared.NextInt64(1, 1_000_000), Origen = OrigenReconocimiento.Local,
            Puntos = puntos, Rige = rige, UltimoDiaPago = ultimo, SinVencimiento = sinVenc, ReglaAplicadaId = regla, ValorPuntoSnapshot = valorPunto, Estado = estado,
            NormaSustento = sinVenc ? "N" : null, DocumentoSustentoId = sinVenc ? 1 : null,
        };
        db.Reconocimientos.Add(r);
        await db.SaveChangesAsync();
        return r.Id;
    }

    [Fact]
    public async Task Mi_carrera_devuelve_puntos_vigentes_monto_proximo_vencimiento_y_saldo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cc-mi");
        var regla = await Regla(d, inst);
        var persona = await Persona(d, inst, "1-1", null);
        await Rec(d, inst, persona, regla, 6m, new(2024, 1, 1), new(2028, 12, 31));                       // vigente, vence 2028
        await Rec(d, inst, persona, regla, 4m, new(2025, 1, 1), new(2027, 6, 30), "Capacitacion");        // vigente, vence antes
        await Rec(d, inst, persona, regla, 10m, new(2010, 1, 1), null, sinVenc: true);                    // vigente sin vencimiento: no cuenta para proximo
        await Rec(d, inst, persona, regla, 8m, new(2015, 1, 1), new(2020, 12, 31), estado: EstadoReconocimiento.Historico); // no suma
        await using (var db = d.Admin())
        {
            db.SaldosHorasCarrera.Add(new SaldoHorasCarrera { InstitucionId = inst, PersonaId = persona, Modalidad = ModalidadCurso.Aprovechamiento, HorasRecibidas = 50, HorasUsadas = 40, HorasDisponibles = 10, HorasPerdidas = 0 });
            await db.SaveChangesAsync();
        }
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@cc-mi.test", persona), inst);

        var m = (await cli.GetFromJsonAsync<MiCarrera>("/me/carrera"))!;

        Assert.Equal(20m, m.PuntosVigentes);
        Assert.Equal(20m * 1500m, m.MontoReferenciaMensual);
        Assert.Equal(new DateOnly(2027, 6, 30), m.ProximoVencimiento);
        var s = Assert.Single(m.SaldoHoras);
        Assert.Equal("Aprovechamiento", s.Modalidad);
        Assert.Equal(10m, s.HorasDisponibles);
        Assert.Equal(4, m.LineaTiempo.Count);
        Assert.Contains(m.LineaTiempo, l => l.Estado == "Historico" && l.Puntos == 8m);
        Assert.Contains(m.LineaTiempo, l => l.SinVencimiento && l.Monto == 10m * 1500m);
    }

    [Fact]
    public async Task Mi_carrera_de_otra_persona_respeta_la_regla_de_permiso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cc-perm");
        var propia = await Unidad(d, inst, "UP");
        var ajena = await Unidad(d, inst, "UA");
        var regla = await Regla(d, inst);
        var jefe = await Persona(d, inst, "2-1", propia);
        await using (var db = d.Admin())
        {
            db.Nombramientos.Add(new Nombramiento { InstitucionId = inst, PersonaId = jefe, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad, UnidadId = propia, VigenciaDesde = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var enAlcance = await Persona(d, inst, "2-2", propia);
        var fuera = await Persona(d, inst, "2-3", ajena);
        await Rec(d, inst, enAlcance, regla, 6m, new(2024, 1, 1), new(2028, 12, 31));
        await Rec(d, inst, fuera, regla, 6m, new(2024, 1, 1), new(2028, 12, 31));

        // sin carrera.ver: 403 aunque tenga personas.ver
        var sinPermiso = d.Cliente(await d.UsuarioPoblacion(inst, "s@cc-perm.test", jefe, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/personas/{enAlcance}/carrera")).StatusCode);

        // con carrera.ver y alcance acotado: ve la de su unidad, la ajena es 404
        var conPermiso = d.Cliente(await d.UsuarioPoblacion(inst, "c@cc-perm.test", jefe, ("personas", "ver"), ("carrera", "ver")), inst);
        var ok = (await conPermiso.GetFromJsonAsync<MiCarrera>($"/personas/{enAlcance}/carrera"))!;
        Assert.Equal(6m, ok.PuntosVigentes);
        Assert.Equal(HttpStatusCode.NotFound, (await conPermiso.GetAsync($"/personas/{fuera}/carrera")).StatusCode);

        // el dueno ve la suya por /me y no la ajena por la ruta de RH
        var dueno = d.Cliente(await d.UsuarioPoblacion(inst, "d@cc-perm.test", enAlcance), inst);
        Assert.Equal(6m, (await dueno.GetFromJsonAsync<MiCarrera>("/me/carrera"))!.PuntosVigentes);
        Assert.Equal(HttpStatusCode.Forbidden, (await dueno.GetAsync($"/personas/{fuera}/carrera")).StatusCode);
    }

    [Fact]
    public async Task Reporte_vigencia_a_fecha_lista_solo_los_vigentes_a_esa_fecha()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cc-vig");
        var regla = await Regla(d, inst);
        var u = await Unidad(d, inst, "U1");
        var p = await Persona(d, inst, "3-1", u);
        var vigente = await Rec(d, inst, p, regla, 6m, new(2024, 1, 1), new(2028, 12, 31));
        await Rec(d, inst, p, regla, 5m, new(2015, 1, 1), new(2019, 12, 31), estado: EstadoReconocimiento.Historico);   // vencido al corte
        await Rec(d, inst, p, regla, 3m, new(2027, 1, 1), new(2031, 12, 31));                                          // aun no rige al corte
        await Rec(d, inst, p, regla, 2m, new(2023, 1, 1), new(2027, 12, 31), estado: EstadoReconocimiento.Anulado);    // anulado
        var gestor = d.Cliente(await d.Usuario(inst, "g@cc-vig.test", false, ("carrera", "gestionar")), inst);
        var sinPermiso = d.Cliente(await d.Usuario(inst, "n@cc-vig.test", false, ("carrera", "ver")), inst);

        var r = (await gestor.GetFromJsonAsync<Vigencia>("/carrera/reportes/vigencia?fecha=2026-06-30"))!;

        var fila = Assert.Single(r.Filas);
        Assert.Equal(vigente, fila.ReconocimientoId);
        Assert.Equal(6m * 1500m, fila.Monto);
        Assert.Equal("Unidad U1", fila.Unidad);
        Assert.Equal(6m, r.TotalPuntos);
        Assert.Equal(9000m, r.TotalMonto);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync("/carrera/reportes/vigencia?fecha=2026-06-30")).StatusCode);
    }

    [Fact]
    public async Task Reporte_vencimientos_agrupa_por_mes_unidad_tipo_con_monto()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cc-venc");
        var regla = await Regla(d, inst);
        var u1 = await Unidad(d, inst, "U1");
        var u2 = await Unidad(d, inst, "U2");
        var p1 = await Persona(d, inst, "4-1", u1);
        var p2 = await Persona(d, inst, "4-2", u1);
        var p3 = await Persona(d, inst, "4-3", u2);
        await Rec(d, inst, p1, regla, 6m, new(2024, 1, 1), new(2027, 3, 31));                  // 2027-03 U1 Grado
        await Rec(d, inst, p2, regla, 4m, new(2024, 1, 1), new(2027, 3, 15));                  // 2027-03 U1 Grado (mismo grupo)
        await Rec(d, inst, p3, regla, 2m, new(2024, 1, 1), new(2027, 3, 20));                  // 2027-03 U2 Grado
        await Rec(d, inst, p1, regla, 5m, new(2024, 1, 1), new(2027, 4, 30), "Capacitacion");  // 2027-04 U1 Capacitacion
        await Rec(d, inst, p1, regla, 9m, new(2010, 1, 1), null, sinVenc: true);               // sin vencimiento: fuera
        await Rec(d, inst, p1, regla, 7m, new(2024, 1, 1), new(2029, 1, 31));                  // fuera del rango
        var gestor = d.Cliente(await d.Usuario(inst, "g@cc-venc.test", false, ("carrera", "gestionar")), inst);

        var r = (await gestor.GetFromJsonAsync<Vencimientos>("/carrera/reportes/vencimientos?desde=2027-01-01&hasta=2027-12-31"))!;

        Assert.Equal(3, r.Grupos.Count);
        var g1 = Assert.Single(r.Grupos, g => g.Mes == "2027-03" && g.UnidadId == u1);
        Assert.Equal("GradoAcademico", g1.Tipo);
        Assert.Equal(2, g1.Cantidad);
        Assert.Equal(10m, g1.Puntos);
        Assert.Equal(15000m, g1.Monto);
        Assert.Single(r.Grupos, g => g.Mes == "2027-03" && g.UnidadId == u2 && g.Monto == 3000m);
        Assert.Single(r.Grupos, g => g.Mes == "2027-04" && g.Tipo == "Capacitacion" && g.Monto == 7500m);
        Assert.Equal(25500m, r.TotalMonto);
    }

    [Fact]
    public async Task Reportes_y_mi_carrera_no_devuelven_reconocimientos_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cc-aisl-a");
        var b = await d.Institucion("cc-aisl-b");
        var reglaA = await Regla(d, a);
        var reglaB = await Regla(d, b);
        var pa = await Persona(d, a, "5-1", null);
        var pb = await Persona(d, b, "5-2", null);
        await Rec(d, a, pa, reglaA, 6m, new(2024, 1, 1), new(2028, 12, 31));
        await Rec(d, b, pb, reglaB, 99m, new(2024, 1, 1), new(2028, 12, 31));
        var gestorA = d.Cliente(await d.Usuario(a, "g@cc-aisl.test", false, ("carrera", "gestionar"), ("carrera", "ver")), a);

        var vig = (await gestorA.GetFromJsonAsync<Vigencia>("/carrera/reportes/vigencia?fecha=2026-06-30"))!;
        Assert.Equal(6m, vig.TotalPuntos);
        Assert.DoesNotContain(vig.Filas, f => f.PersonaId == pb);
        var ven = (await gestorA.GetFromJsonAsync<Vencimientos>("/carrera/reportes/vencimientos?desde=2028-01-01&hasta=2028-12-31"))!;
        Assert.Equal(6m * 1500m, ven.TotalMonto);
        // la persona de otra institucion ni existe para el actor
        Assert.Equal(HttpStatusCode.NotFound, (await gestorA.GetAsync($"/personas/{pb}/carrera")).StatusCode);
    }
}
