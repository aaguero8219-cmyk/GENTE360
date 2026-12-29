using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Novedades;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 33 (HU-PLA-07, R13): las novedades de Gente 360 (nombramientos, ceses y carrera profesional) llegan a planilla por
/// sincronizacion idempotente con huella y versiones; una fila que falla queda en Error y se reintenta.
/// </summary>
public class SincronizadorNovedadesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    /// <summary>Sincronizador cuya validacion rechaza una fila dada, para ejercitar el camino de error.</summary>
    private sealed class SincronizadorQueFalla(Gente360DbContext g, PlanillasDbContext p, TimeProvider r, string origenId)
        : SincronizadorNovedadesPlanilla(g, p, r)
    {
        protected override void Validar(FilaOrigen fila)
        {
            if (fila.OrigenId == origenId) throw new InvalidOperationException("Fila de prueba invalida");
            base.Validar(fila);
        }
    }

    private async Task<ResultadoSincronizacion> Sincronizar(long inst, string? fallaOrigenId = null)
    {
        var ctx = new ContextoPrueba { InstitucionId = inst };
        await using var g = pg.CrearContextoApp(ctx);
        await using var p = pg.CrearPlanillasApp(ctx);
        var s = fallaOrigenId is null
            ? new SincronizadorNovedadesPlanilla(g, p, TimeProvider.System)
            : new SincronizadorQueFalla(g, p, TimeProvider.System, fallaOrigenId);
        return await s.SincronizarAsync(inst, default);
    }

    private async Task<List<NovedadPlanilla>> Novedades(long inst)
    {
        await using var p = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst });
        return await p.Novedades.AsNoTracking().Where(x => x.InstitucionId == inst)
            .OrderBy(x => x.Origen).ThenBy(x => x.OrigenId).ThenBy(x => x.Version).ToListAsync();
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-" + codigo, Nombre = "Ana",
            PrimerApellido = "Mora", Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Nombramiento(DatosTenant d, long inst, long persona, DateOnly desde, DateOnly? hasta = null, string puesto = "Analista")
    {
        await using var db = d.Admin();
        var n = new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = puesto, Clase = "Profesional", Jornada = "Completa",
            Condicion = Condicion.Propiedad, VigenciaDesde = desde, VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    private static async Task<long> Cese(DatosTenant d, long inst, long persona, long? nombramiento, DateOnly fecha)
    {
        await using var db = d.Admin();
        var c = new Cese { InstitucionId = inst, PersonaId = persona, NombramientoId = nombramiento, Motivo = "Renuncia", Fecha = fecha, FechaCreacion = DateTimeOffset.UtcNow };
        db.Ceses.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private static async Task<long> NovedadCarrera(DatosTenant d, long inst, long persona, DateOnly fecha)
    {
        await using var db = d.Admin();
        var n = new NovedadCarrera
        {
            InstitucionId = inst, PersonaId = persona, Tipo = TipoNovedad.Alta, Puntos = 10.5m, Valor = 98765.43m, Proporcion = 1m,
            FechaEfectiva = fecha, EstadoEntrega = EstadoEntrega.Pendiente,
        };
        db.Novedades.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    private async Task<(DatosTenant D, long Inst, long Persona)> Escenario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        return (d, inst, await Persona(d, inst, codigo));
    }

    [Fact]
    public async Task Primer_nombramiento_llega_como_ingreso_y_el_segundo_como_movimiento()
    {
        var (d, inst, persona) = await Escenario("sn-ing");
        var n1 = await Nombramiento(d, inst, persona, new DateOnly(2026, 1, 1), new DateOnly(2026, 7, 1));
        var n2 = await Nombramiento(d, inst, persona, new DateOnly(2026, 7, 1), puesto: "Coordinador");

        var r = await Sincronizar(inst);
        Assert.Equal(new ResultadoSincronizacion(2, 0, 0, 0), r);
        var lista = await Novedades(inst);
        var ingreso = Assert.Single(lista, x => x.OrigenId == n1.ToString());
        var movimiento = Assert.Single(lista, x => x.OrigenId == n2.ToString());
        Assert.Equal((OrigenNovedad.Nombramiento, TipoNovedadPlanilla.Ingreso, new DateOnly(2026, 1, 1), EstadoNovedad.Recibida, 1),
            (ingreso.Origen, ingreso.Tipo, ingreso.FechaRige, ingreso.Estado, ingreso.Version));
        Assert.Equal((TipoNovedadPlanilla.Movimiento, new DateOnly(2026, 7, 1), EstadoNovedad.Recibida),
            (movimiento.Tipo, movimiento.FechaRige, movimiento.Estado));
        Assert.Equal(64, ingreso.Huella.Length);
        Assert.Equal("Coordinador", JsonDocument.Parse(movimiento.DetalleJson).RootElement.GetProperty("puesto").GetString());
        Assert.All(lista, x => Assert.Null(x.RegistradoPor));
    }

    [Fact]
    public async Task Cese_llega_con_su_fecha_de_rige()
    {
        var (d, inst, persona) = await Escenario("sn-cese");
        var n = await Nombramiento(d, inst, persona, new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 1));
        var c = await Cese(d, inst, persona, n, new DateOnly(2026, 3, 31));

        await Sincronizar(inst);
        var cese = Assert.Single(await Novedades(inst), x => x.Origen == OrigenNovedad.Cese);
        Assert.Equal((c.ToString(), TipoNovedadPlanilla.Cese, new DateOnly(2026, 3, 31), persona, EstadoNovedad.Recibida),
            (cese.OrigenId, cese.Tipo, cese.FechaRige, cese.PersonaId, cese.Estado));
        Assert.Equal("Renuncia", JsonDocument.Parse(cese.DetalleJson).RootElement.GetProperty("motivo").GetString());
    }

    [Fact]
    public async Task Novedad_de_carrera_llega_sin_cambiar_su_estado_de_entrega()
    {
        var (d, inst, persona) = await Escenario("sn-car");
        var nc = await NovedadCarrera(d, inst, persona, new DateOnly(2026, 5, 1));

        await Sincronizar(inst);
        var car = Assert.Single(await Novedades(inst), x => x.Origen == OrigenNovedad.Carrera);
        Assert.Equal((nc.ToString(), TipoNovedadPlanilla.CarreraAlta, new DateOnly(2026, 5, 1)), (car.OrigenId, car.Tipo, car.FechaRige));
        // el detalle de carrera no lleva el valor en colones
        Assert.DoesNotContain("98765", car.DetalleJson);
        Assert.False(JsonDocument.Parse(car.DetalleJson).RootElement.TryGetProperty("valor", out _));

        await using var db = d.Admin();
        var origen = await db.Novedades.AsNoTracking().SingleAsync(x => x.Id == nc);
        Assert.Equal((EstadoEntrega.Pendiente, (DateOnly?)null), (origen.EstadoEntrega, origen.FechaEntrega));
    }

    [Fact]
    public async Task Sincronizar_dos_veces_no_duplica()
    {
        var (d, inst, persona) = await Escenario("sn-idem");
        var n = await Nombramiento(d, inst, persona, new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 1));
        await Cese(d, inst, persona, n, new DateOnly(2026, 3, 31));
        await NovedadCarrera(d, inst, persona, new DateOnly(2026, 2, 1));

        Assert.Equal(new ResultadoSincronizacion(3, 0, 0, 0), await Sincronizar(inst));
        Assert.Equal(new ResultadoSincronizacion(0, 0, 3, 0), await Sincronizar(inst));
        Assert.Equal(3, (await Novedades(inst)).Count);
    }

    [Fact]
    public async Task Nombramiento_corregido_crea_version_2()
    {
        var (d, inst, persona) = await Escenario("sn-ver");
        var n = await Nombramiento(d, inst, persona, new DateOnly(2026, 1, 1));
        await Sincronizar(inst);

        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE nombramiento SET puesto = 'Analista corregido' WHERE id = {0}", n);
        Assert.Equal(new ResultadoSincronizacion(0, 1, 0, 0), await Sincronizar(inst));

        var lista = await Novedades(inst);
        Assert.Equal(2, lista.Count);
        Assert.Equal((1, EstadoNovedad.Sustituida), (lista[0].Version, lista[0].Estado));
        Assert.Equal((2, EstadoNovedad.Recibida), (lista[1].Version, lista[1].Estado));
        Assert.NotEqual(lista[0].Huella, lista[1].Huella);
        Assert.Equal("Analista corregido", JsonDocument.Parse(lista[1].DetalleJson).RootElement.GetProperty("puesto").GetString());
        Assert.Equal(new ResultadoSincronizacion(0, 0, 1, 0), await Sincronizar(inst));
    }

    [Fact]
    public async Task Fila_con_error_se_reintenta()
    {
        var (d, inst, persona) = await Escenario("sn-err");
        var mala = await Nombramiento(d, inst, persona, new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 1));
        await Cese(d, inst, persona, mala, new DateOnly(2026, 3, 31));
        await NovedadCarrera(d, inst, persona, new DateOnly(2026, 2, 1));

        Assert.Equal(new ResultadoSincronizacion(2, 0, 0, 1), await Sincronizar(inst, mala.ToString()));
        var lista = await Novedades(inst);
        Assert.Equal(3, lista.Count);
        var error = Assert.Single(lista, x => x.Origen == OrigenNovedad.Nombramiento);
        Assert.Equal(EstadoNovedad.Error, error.Estado);
        Assert.Contains("Fila de prueba invalida", error.Mensaje);
        Assert.All(lista.Where(x => x.Origen != OrigenNovedad.Nombramiento), x => Assert.Equal(EstadoNovedad.Recibida, x.Estado));

        // con la validacion normal la siguiente corrida la recibe (misma fila, sin version nueva)
        Assert.Equal(new ResultadoSincronizacion(1, 0, 2, 0), await Sincronizar(inst));
        var recibida = Assert.Single(await Novedades(inst), x => x.Origen == OrigenNovedad.Nombramiento);
        Assert.Equal((error.Id, EstadoNovedad.Recibida, 1, (string?)null), (recibida.Id, recibida.Estado, recibida.Version, recibida.Mensaje));
        Assert.Equal(64, recibida.Huella.Length);
    }

    [Fact]
    public async Task Solo_sincroniza_la_institucion_indicada()
    {
        var (dA, instA, personaA) = await Escenario("sn-aislaA");
        var (dB, instB, personaB) = await Escenario("sn-aislaB");
        await Nombramiento(dA, instA, personaA, new DateOnly(2026, 1, 1));
        await Nombramiento(dB, instB, personaB, new DateOnly(2026, 1, 1));
        await NovedadCarrera(dB, instB, personaB, new DateOnly(2026, 2, 1));

        Assert.Equal(new ResultadoSincronizacion(1, 0, 0, 0), await Sincronizar(instA));
        Assert.Single(await Novedades(instA));
        Assert.Empty(await Novedades(instB));
    }

    [Fact]
    public async Task Fecha_de_rige_fuera_de_rango_queda_en_error_y_al_corregirla_se_recibe()
    {
        var (d, inst, persona) = await Escenario("sn-fecha");
        var n = await Nombramiento(d, inst, persona, new DateOnly(1800, 1, 1));

        Assert.Equal(new ResultadoSincronizacion(0, 0, 0, 1), await Sincronizar(inst));
        var error = Assert.Single(await Novedades(inst));
        Assert.Equal(EstadoNovedad.Error, error.Estado);

        // corregida en su origen: la misma fila pasa a Recibida con la fecha nueva (el trigger admite cambiar tipo y fecha_rige)
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE nombramiento SET vigencia_desde = DATE '2026-02-01' WHERE id = {0}", n);
        Assert.Equal(new ResultadoSincronizacion(1, 0, 0, 0), await Sincronizar(inst));
        var recibida = Assert.Single(await Novedades(inst));
        Assert.Equal((error.Id, EstadoNovedad.Recibida, new DateOnly(2026, 2, 1), 1), (recibida.Id, recibida.Estado, recibida.FechaRige, recibida.Version));
    }
}
