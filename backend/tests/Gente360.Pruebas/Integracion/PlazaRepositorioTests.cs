using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Repositorio de plazas ejercido con el rol de la app (RLS real). Cubre alta (+ numero duplicado),
/// movimientos tipados sobre vacante / ocupada, congelar/reactivar, eliminar, la dotacion agregada
/// (conteos + montos, acotada por unidad) y el aislamiento entre instituciones (doble barrera).
/// </summary>
public class PlazaRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Corte = new(2026, 6, 1);

    private static PlazaAltaDatos Alta(string numero, long? unidad = null, decimal? monto = 1000m) =>
        new(numero, "Profesional 1", "Completa", unidad, Condicion.Propiedad, "C1", monto, "PART-1", "alta inicial", new DateOnly(2026, 1, 1));

    private static Gente360DbContext App(PostgresFixture pg, long inst) =>
        pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private static async Task<long> SembrarUnidad(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "Unidad " + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "pl-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", SegundoApellido = "Vega", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Ocupa la plaza: nombramiento vigente con ese plaza_id (rango [desde, hasta)).</summary>
    private static async Task Ocupar(DatosTenant d, long inst, long persona, long plazaId, DateOnly desde, DateOnly? hasta = null)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "Profesional", Clase = "P1", Jornada = "Completa",
            Condicion = Condicion.Propiedad, VigenciaDesde = desde, VigenciaHasta = hasta, PlazaId = plazaId,
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ Alta

    [Fact]
    public async Task Crear_inserta_plaza_activa_movimiento_creacion_y_bitacora()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-crea");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);

        var (res, plaza) = await repo.CrearAsync(inst, 7, Alta("P-0001", monto: 1500m));
        Assert.Equal(ResultadoPlaza.Ok, res);
        Assert.NotNull(plaza);
        Assert.True(plaza!.Id > 0);
        Assert.Equal(EstadoPlaza.Activa, plaza.Estado);

        await using var admin = datos.Admin();
        var guardada = await admin.Plazas.SingleAsync(p => p.Id == plaza.Id);
        Assert.Equal("P-0001", guardada.Numero);
        Assert.Equal(EstadoPlaza.Activa, guardada.Estado);
        Assert.Equal(1500m, guardada.MontoBase);

        var mov = await admin.MovimientosPlaza.SingleAsync(m => m.PlazaId == plaza.Id);
        Assert.Equal(TipoMovimientoPlaza.Creacion, mov.Tipo);
        Assert.Equal(EstadoPlaza.Activa, mov.Estado);
        Assert.Equal(1500m, mov.MontoBase);
        Assert.Equal(7, mov.RegistradoPor);

        Assert.True(await admin.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "plaza_creacion"
            && b.Entidad == "Plaza" && b.EntidadId == plaza.Id.ToString()));
    }

    [Fact]
    public async Task Crear_con_numero_duplicado_devuelve_NumeroDuplicado()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-dup");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);

        Assert.Equal(ResultadoPlaza.Ok, (await repo.CrearAsync(inst, 1, Alta("P-DUP"))).Item1);
        var (res, plaza) = await repo.CrearAsync(inst, 1, Alta("P-DUP"));
        Assert.Equal(ResultadoPlaza.NumeroDuplicado, res);
        Assert.Null(plaza);

        await using var admin = datos.Admin();
        Assert.Equal(1, await admin.Plazas.CountAsync(p => p.InstitucionId == inst && p.Numero == "P-DUP"));
    }

    // ------------------------------------------------------------------ Movimientos sobre vacante / ocupada

    [Fact]
    public async Task Trasladar_vacante_actualiza_unidad_e_inserta_movimiento()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-tras");
        var u1 = await SembrarUnidad(datos, inst, "tras1");
        var u2 = await SembrarUnidad(datos, inst, "tras2");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-TR", unidad: u1));

        var res = await repo.TrasladarAsync(inst, 1, plaza!.Id, u2, "reubicacion", Corte);
        Assert.Equal(ResultadoPlaza.Ok, res);

        await using var admin = datos.Admin();
        Assert.Equal(u2, (await admin.Plazas.SingleAsync(p => p.Id == plaza.Id)).UnidadId);
        var mov = await admin.MovimientosPlaza.SingleAsync(m => m.PlazaId == plaza.Id && m.Tipo == TipoMovimientoPlaza.Traslado);
        Assert.Equal(u2, mov.UnidadId);
    }

    [Fact]
    public async Task Trasladar_ocupada_devuelve_RequiereVacante_sin_cambios()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-trasocu");
        var u1 = await SembrarUnidad(datos, inst, "to1");
        var u2 = await SembrarUnidad(datos, inst, "to2");
        var persona = await SembrarPersona(datos, inst, "to");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-TRO", unidad: u1));
        await Ocupar(datos, inst, persona, plaza!.Id, new DateOnly(2026, 1, 1));

        var res = await repo.TrasladarAsync(inst, 1, plaza.Id, u2, "reubicacion", Corte);
        Assert.Equal(ResultadoPlaza.RequiereVacante, res);

        await using var admin = datos.Admin();
        Assert.Equal(u1, (await admin.Plazas.SingleAsync(p => p.Id == plaza.Id)).UnidadId);
        Assert.False(await admin.MovimientosPlaza.AnyAsync(m => m.PlazaId == plaza.Id && m.Tipo == TipoMovimientoPlaza.Traslado));
    }

    [Fact]
    public async Task Reclasificar_vacante_ok_y_ocupada_requiere_vacante()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-recl");
        var persona = await SembrarPersona(datos, inst, "recl");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, vac) = await repo.CrearAsync(inst, 1, Alta("P-RV"));
        var (_, ocu) = await repo.CrearAsync(inst, 1, Alta("P-RO"));
        await Ocupar(datos, inst, persona, ocu!.Id, new DateOnly(2026, 1, 1));

        Assert.Equal(ResultadoPlaza.Ok,
            await repo.ReclasificarAsync(inst, 1, vac!.Id, "Profesional 2", "Media", Condicion.Interino, "ascenso", Corte));
        Assert.Equal(ResultadoPlaza.RequiereVacante,
            await repo.ReclasificarAsync(inst, 1, ocu.Id, "Profesional 2", "Media", Condicion.Interino, "ascenso", Corte));

        await using var admin = datos.Admin();
        var g = await admin.Plazas.SingleAsync(p => p.Id == vac.Id);
        Assert.Equal("Profesional 2", g.Clase);
        Assert.Equal("Media", g.Jornada);
        Assert.Equal(Condicion.Interino, g.Condicion);
        Assert.Equal("Profesional 1", (await admin.Plazas.SingleAsync(p => p.Id == ocu.Id)).Clase);
    }

    [Fact]
    public async Task CambiarPresupuesto_vacante_actualiza_categoria_monto_partida()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-pres");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-PR", monto: 1000m));

        var res = await repo.CambiarPresupuestoAsync(inst, 1, plaza!.Id, "C9", 2500m, "PART-9", "reajuste", Corte);
        Assert.Equal(ResultadoPlaza.Ok, res);

        await using var admin = datos.Admin();
        var g = await admin.Plazas.SingleAsync(p => p.Id == plaza.Id);
        Assert.Equal("C9", g.CategoriaSalarial);
        Assert.Equal(2500m, g.MontoBase);
        Assert.Equal("PART-9", g.Partida);
        Assert.True(await admin.MovimientosPlaza.AnyAsync(m => m.PlazaId == plaza.Id && m.Tipo == TipoMovimientoPlaza.CambioPresupuesto && m.MontoBase == 2500m));
    }

    // ------------------------------------------------------------------ Congelar / reactivar / eliminar

    [Fact]
    public async Task Congelar_ocupada_y_reactivar_cambian_estado()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-cong");
        var persona = await SembrarPersona(datos, inst, "cong");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-CG"));
        await Ocupar(datos, inst, persona, plaza!.Id, new DateOnly(2026, 1, 1));

        Assert.Equal(ResultadoPlaza.Ok, await repo.CongelarAsync(inst, 1, plaza.Id, "recorte", Corte));
        await using (var admin = datos.Admin())
            Assert.Equal(EstadoPlaza.Congelada, (await admin.Plazas.SingleAsync(p => p.Id == plaza.Id)).Estado);

        Assert.Equal(ResultadoPlaza.Ok, await repo.ReactivarAsync(inst, 1, plaza.Id, "restitucion", Corte));
        await using (var admin = datos.Admin())
            Assert.Equal(EstadoPlaza.Activa, (await admin.Plazas.SingleAsync(p => p.Id == plaza.Id)).Estado);
    }

    [Fact]
    public async Task Congelar_dos_veces_o_reactivar_activa_devuelve_ReglaInvalida()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-cong2");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-CG2"));

        Assert.Equal(ResultadoPlaza.Ok, await repo.CongelarAsync(inst, 1, plaza!.Id, "x", Corte));
        // ya congelada -> ReglaInvalida
        Assert.Equal(ResultadoPlaza.ReglaInvalida, await repo.CongelarAsync(inst, 1, plaza.Id, "x", Corte));

        var (_, activa) = await repo.CrearAsync(inst, 1, Alta("P-CG3"));
        // reactivar una plaza que no esta congelada -> ReglaInvalida
        Assert.Equal(ResultadoPlaza.ReglaInvalida, await repo.ReactivarAsync(inst, 1, activa!.Id, "x", Corte));
    }

    [Fact]
    public async Task Eliminar_vacante_y_luego_cualquier_movimiento_devuelve_PlazaEliminada()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-elim");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-EL"));

        Assert.Equal(ResultadoPlaza.Ok, await repo.EliminarAsync(inst, 1, plaza!.Id, "supresion", Corte));
        await using (var admin = datos.Admin())
            Assert.Equal(EstadoPlaza.Eliminada, (await admin.Plazas.SingleAsync(p => p.Id == plaza.Id)).Estado);

        Assert.Equal(ResultadoPlaza.PlazaEliminada, await repo.TrasladarAsync(inst, 1, plaza.Id, null, "x", Corte));
        Assert.Equal(ResultadoPlaza.PlazaEliminada, await repo.CongelarAsync(inst, 1, plaza.Id, "x", Corte));
        Assert.Equal(ResultadoPlaza.PlazaEliminada, await repo.EliminarAsync(inst, 1, plaza.Id, "x", Corte));
    }

    [Fact]
    public async Task Movimiento_sobre_plaza_inexistente_devuelve_NoEncontrada()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-noenc");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        Assert.Equal(ResultadoPlaza.NoEncontrada, await repo.CongelarAsync(inst, 1, 999999, "x", Corte));
    }

    // ------------------------------------------------------------------ Listado / detalle

    [Fact]
    public async Task Listar_trae_ocupante_vigente_y_filtra_por_ocupacion()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-list");
        var persona = await SembrarPersona(datos, inst, "list");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, ocu) = await repo.CrearAsync(inst, 1, Alta("P-L1"));
        await repo.CrearAsync(inst, 1, Alta("P-L2"));
        await Ocupar(datos, inst, persona, ocu!.Id, new DateOnly(2026, 1, 1));

        var todas = await repo.ListarAsync(inst, new FiltroPlazas(null, null, null, null, null, 1, 50), Corte);
        Assert.Equal(2, todas.Total);
        var filaOcu = todas.Items.Single(f => f.Id == ocu.Id);
        Assert.NotNull(filaOcu.Ocupante);
        Assert.Equal(persona, filaOcu.Ocupante!.PersonaId);
        Assert.Contains("Ana", filaOcu.Ocupante.PersonaNombre);

        var ocupadas = await repo.ListarAsync(inst, new FiltroPlazas(null, null, null, null, "ocupada", 1, 50), Corte);
        Assert.Equal(1, ocupadas.Total);
        Assert.Equal(ocu.Id, ocupadas.Items.Single().Id);

        var vacantes = await repo.ListarAsync(inst, new FiltroPlazas(null, null, null, null, "vacante", 1, 50), Corte);
        Assert.Equal(1, vacantes.Total);
        Assert.Null(vacantes.Items.Single().Ocupante);
    }

    [Fact]
    public async Task Detalle_trae_plaza_ocupante_e_historial_ordenado()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-det");
        var persona = await SembrarPersona(datos, inst, "det");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, plaza) = await repo.CrearAsync(inst, 1, Alta("P-DET"));
        await repo.CambiarPresupuestoAsync(inst, 1, plaza!.Id, "C2", 3000m, "PART-2", "reajuste", new DateOnly(2026, 2, 1));
        await Ocupar(datos, inst, persona, plaza.Id, new DateOnly(2026, 3, 1));

        var det = await repo.DetalleAsync(inst, plaza.Id, Corte);
        Assert.NotNull(det);
        Assert.Equal(plaza.Id, det!.Plaza.Id);
        Assert.NotNull(det.Ocupante);
        Assert.Equal(persona, det.Ocupante!.PersonaId);
        Assert.Equal(2, det.Movimientos.Count);
        Assert.Equal(TipoMovimientoPlaza.Creacion, det.Movimientos[0].Tipo);
        Assert.Equal(TipoMovimientoPlaza.CambioPresupuesto, det.Movimientos[1].Tipo);

        Assert.Null(await repo.DetalleAsync(inst, 999999, Corte));
    }

    // ------------------------------------------------------------------ Dotacion

    [Fact]
    public async Task Dotacion_cuenta_ocupadas_vacantes_congeladas_y_montos_por_unidad()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-dota");
        var uA = await SembrarUnidad(datos, inst, "dotaA");
        var uB = await SembrarUnidad(datos, inst, "dotaB");
        var persona = await SembrarPersona(datos, inst, "dota");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        var (_, p1) = await repo.CrearAsync(inst, 1, Alta("P-D1", unidad: uA, monto: 1000m)); // ocupada
        await repo.CrearAsync(inst, 1, Alta("P-D2", unidad: uA, monto: 2000m));               // vacante
        var (_, p3) = await repo.CrearAsync(inst, 1, Alta("P-D3", unidad: uA, monto: 500m));  // congelada
        await repo.CrearAsync(inst, 1, Alta("P-D4", unidad: uB, monto: 9000m));               // otra unidad
        await Ocupar(datos, inst, persona, p1!.Id, new DateOnly(2026, 1, 1));
        await repo.CongelarAsync(inst, 1, p3!.Id, "recorte", new DateOnly(2026, 2, 1));

        var total = await repo.DotacionAsync(inst, null, Corte);
        var filaA = total.Single(x => x.UnidadId == uA);
        Assert.Equal(3, filaA.Plazas);
        Assert.Equal(1, filaA.Ocupadas);
        Assert.Equal(1, filaA.Vacantes);   // solo P-D2 (P-D3 congelada no cuenta como vacante)
        Assert.Equal(1, filaA.Congeladas);
        Assert.Equal(3500m, filaA.MontoAutorizado);
        Assert.Equal(1000m, filaA.MontoOcupado);
        Assert.Contains(total, x => x.UnidadId == uB && x.Plazas == 1 && x.MontoAutorizado == 9000m);

        var soloA = await repo.DotacionAsync(inst, new HashSet<long> { uA }, Corte);
        Assert.Single(soloA);
        Assert.Equal(uA, soloA[0].UnidadId);
    }

    [Fact]
    public async Task Dotacion_excluye_eliminadas()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("plr-dotael");
        var u = await SembrarUnidad(datos, inst, "del");
        await using var db = App(pg, inst);
        var repo = new PlazaRepositorio(db);
        await repo.CrearAsync(inst, 1, Alta("P-X1", unidad: u, monto: 1000m));
        var (_, elim) = await repo.CrearAsync(inst, 1, Alta("P-X2", unidad: u, monto: 5000m));
        await repo.EliminarAsync(inst, 1, elim!.Id, "supresion", new DateOnly(2026, 2, 1));

        var fila = (await repo.DotacionAsync(inst, null, Corte)).Single(x => x.UnidadId == u);
        Assert.Equal(1, fila.Plazas);
        Assert.Equal(1000m, fila.MontoAutorizado);
    }

    // ------------------------------------------------------------------ Aislamiento

    [Fact]
    public async Task Aislamiento_una_institucion_no_ve_plazas_de_otra()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("plr-isoA");
        var b = await datos.Institucion("plr-isoB");
        var uA = await SembrarUnidad(datos, a, "isoA");
        var uB = await SembrarUnidad(datos, b, "isoB");
        await using (var dbA = App(pg, a))
            await new PlazaRepositorio(dbA).CrearAsync(a, 1, Alta("P-A", unidad: uA, monto: 1000m));
        await using (var dbB = App(pg, b))
            await new PlazaRepositorio(dbB).CrearAsync(b, 1, Alta("P-B", unidad: uB, monto: 2000m));

        await using var appB = App(pg, b);
        var repoB = new PlazaRepositorio(appB);
        // B solo ve lo suyo
        var listaB = await repoB.ListarAsync(b, new FiltroPlazas(null, null, null, null, null, 1, 50), Corte);
        Assert.Equal(1, listaB.Total);
        Assert.Equal("P-B", listaB.Items.Single().Numero);
        Assert.Single(await repoB.DotacionAsync(b, null, Corte));
        // aun pidiendo la institucion A, la RLS + doble barrera no devuelve nada de A
        Assert.Empty((await repoB.ListarAsync(a, new FiltroPlazas(null, null, null, null, null, 1, 50), Corte)).Items);
        Assert.Empty(await repoB.DotacionAsync(a, null, Corte));
    }
}
