using Gente360.Dominio.Expediente;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Permisos;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Repos de permisos/licencias ejercidos con el rol de la app (RLS real).</summary>
public class PermisosRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static TipoPermiso Tipo(long inst, string codigo, UnidadMedidaPermiso u = UnidadMedidaPermiso.Dias, decimal? tope = null) => new()
    {
        InstitucionId = inst, Nombre = "Tipo " + codigo, Codigo = codigo, ConGoce = true, UnidadMedida = u, TopeAnual = tope,
    };

    private static SolicitudPermiso SolDias(long inst, long persona, long tipo, DateOnly desde, DateOnly hasta, decimal cant, DateTimeOffset? creada = null) => new()
    {
        InstitucionId = inst, PersonaId = persona, TipoPermisoId = tipo, FechaDesde = desde, FechaHasta = hasta, Cantidad = cant,
        SolicitadoPor = 1, FechaCreacion = creada ?? DateTimeOffset.UtcNow,
    };

    private static SolicitudPermiso SolHoras(long inst, long persona, long tipo, DateOnly fecha, TimeOnly ini, TimeOnly fin) => new()
    {
        InstitucionId = inst, PersonaId = persona, TipoPermisoId = tipo, Fecha = fecha, HoraInicio = ini, HoraFin = fin,
        Cantidad = CalculoPermiso.HorasEntre(ini, fin), SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static async Task<(long Unidad, long Persona)> Sembrar(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "U" + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "prm-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo, UnidadId = u.Id,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return (u.Id, p.Id);
    }

    [Fact]
    public async Task Tipo_crud_y_desactivar_no_borra()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("prm-tipo");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new TipoPermisoRepositorio(db);

        var id = await repo.CrearAsync(Tipo(inst, "MAT", tope: 10), 1);
        await repo.CrearAsync(Tipo(inst, "OTRO"), 1);
        var t = (await repo.ObtenerAsync(inst, id))!;
        Assert.Equal("MAT", t.Codigo);
        Assert.Equal(UnidadMedidaPermiso.Dias, t.UnidadMedida);
        Assert.Equal(10m, t.TopeAnual);

        t.Nombre = "Cambiado";
        t.Activo = false;
        await repo.ActualizarAsync(t, 1);

        var activos = await repo.ListarAsync(inst, true);
        Assert.DoesNotContain(activos, x => x.Id == id);
        var todos = await repo.ListarAsync(inst, false);
        Assert.Contains(todos, x => x.Id == id && x.Nombre == "Cambiado" && !x.Activo);

        await using var admin = datos.Admin();
        var acciones = await admin.Bitacora.Where(x => x.InstitucionId == inst && x.Entidad == "tipopermiso").Select(x => x.Accion).ToListAsync();
        Assert.Equal(2, acciones.Count(x => x == "tipo_permiso_alta"));
        Assert.Contains("tipo_permiso_modificacion", acciones);
    }

    [Fact]
    public async Task ConsumoAnual_suma_solicitada_y_aprobada_del_anio_e_ignora_resto()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("prm-con");
        var (_, persona) = await Sembrar(datos, inst, "con");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var tipos = new TipoPermisoRepositorio(db);
        var repo = new SolicitudPermisoRepositorio(db);
        var tipo = await tipos.CrearAsync(Tipo(inst, "CON", tope: 10), 1);
        var otro = await tipos.CrearAsync(Tipo(inst, "CON2"), 1);

        await repo.CrearAsync(SolDias(inst, persona, tipo, new DateOnly(2026, 2, 2), new DateOnly(2026, 2, 3), 2), 1);
        var b = await repo.CrearAsync(SolDias(inst, persona, tipo, new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 4), 3), 1);
        var c = await repo.CrearAsync(SolDias(inst, persona, tipo, new DateOnly(2026, 4, 6), new DateOnly(2026, 4, 6), 1), 1);
        var d = await repo.CrearAsync(SolDias(inst, persona, tipo, new DateOnly(2026, 5, 4), new DateOnly(2026, 5, 4), 1), 1);
        await repo.CrearAsync(SolDias(inst, persona, tipo, new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 5), 5), 1);
        await repo.CrearAsync(SolDias(inst, persona, otro, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2), 2), 1);

        var sb = (await repo.ObtenerAsync(inst, b))!;
        sb.Estado = EstadoSolicitudPermiso.Aprobada;
        await repo.ActualizarAsync(sb, "solicitud_permiso_aprobacion", 2);
        var sc = (await repo.ObtenerAsync(inst, c))!;
        sc.Estado = EstadoSolicitudPermiso.Rechazada;
        await repo.ActualizarAsync(sc, "solicitud_permiso_rechazo", 2);
        var sd = (await repo.ObtenerAsync(inst, d))!;
        sd.Estado = EstadoSolicitudPermiso.Cancelada;
        await repo.ActualizarAsync(sd, "solicitud_permiso_cancelacion", 1);

        Assert.Equal(5m, await repo.ConsumoAnualAsync(inst, persona, tipo, 2026));
        Assert.Equal(5m, await repo.ConsumoAnualAsync(inst, persona, tipo, 2025));
        Assert.Equal(0m, await repo.ConsumoAnualAsync(inst, persona, tipo, 2024));

        var saldo = await new SaldoPermisosServicio(tipos, repo).CalcularAsync(inst, persona, tipo, 2026);
        Assert.True(saldo.TieneTope);
        Assert.Equal(10m, saldo.Tope);
        Assert.Equal(5m, saldo.Consumido);
        Assert.Equal(5m, saldo.Disponible);
        var sinTope = await new SaldoPermisosServicio(tipos, repo).CalcularAsync(inst, persona, otro, 2026);
        Assert.False(sinTope.TieneTope);
        Assert.Null(sinTope.Disponible);
        Assert.Equal(2m, sinTope.Consumido);
    }

    [Fact]
    public async Task Solapa_detecta_traslape_de_dias_y_mismo_dia_de_horas_y_excluye_id()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("prm-sol");
        var (_, persona) = await Sembrar(datos, inst, "sol");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var tipos = new TipoPermisoRepositorio(db);
        var repo = new SolicitudPermisoRepositorio(db);
        var td = await tipos.CrearAsync(Tipo(inst, "DIA"), 1);
        var th = await tipos.CrearAsync(Tipo(inst, "HOR", UnidadMedidaPermiso.Horas), 1);

        var id = await repo.CrearAsync(SolDias(inst, persona, td, new DateOnly(2026, 6, 8), new DateOnly(2026, 6, 12), 5), 1);
        Assert.True(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 20), null, null, null));
        Assert.True(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 8), null, null, null));
        Assert.False(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 20), null, null, id));
        Assert.False(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 13), new DateOnly(2026, 6, 20), null, null, null));

        var hid = await repo.CrearAsync(SolHoras(inst, persona, th, new DateOnly(2026, 7, 6), new TimeOnly(9, 0), new TimeOnly(11, 0)), 1);
        var dia = new DateOnly(2026, 7, 6);
        Assert.True(await repo.SolapaAsync(inst, persona, dia, dia, new TimeOnly(10, 0), new TimeOnly(12, 0), null));
        Assert.False(await repo.SolapaAsync(inst, persona, dia, dia, new TimeOnly(11, 0), new TimeOnly(12, 0), null));
        Assert.False(await repo.SolapaAsync(inst, persona, dia, dia, new TimeOnly(10, 0), new TimeOnly(12, 0), hid));
        // Un permiso de dias que cubre el dia traslapa con una solicitud por horas ese dia.
        Assert.True(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 10), null, null, null));

        var s = (await repo.ObtenerAsync(inst, id))!;
        s.Estado = EstadoSolicitudPermiso.Rechazada;
        await repo.ActualizarAsync(s, "solicitud_permiso_rechazo", 2);
        Assert.False(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 20), null, null, null));
    }

    [Fact]
    public async Task Bandeja_filtra_solicitadas_y_por_unidades()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("prm-ban");
        var (u1, p1) = await Sembrar(datos, inst, "ban1");
        var (u2, p2) = await Sembrar(datos, inst, "ban2");
        var t0 = DateTimeOffset.UtcNow.AddHours(-3);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var tipos = new TipoPermisoRepositorio(db);
        var repo = new SolicitudPermisoRepositorio(db);
        var td = await tipos.CrearAsync(Tipo(inst, "BDI"), 1);
        var th = await tipos.CrearAsync(Tipo(inst, "BHO", UnidadMedidaPermiso.Horas), 1);

        var s1 = await repo.CrearAsync(SolDias(inst, p1, td, new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 8), 3, t0), 1);
        var s2 = await repo.CrearAsync(SolHoras(inst, p2, th, new DateOnly(2026, 7, 9), new TimeOnly(8, 0), new TimeOnly(10, 0)), 1);
        var s3 = await repo.CrearAsync(SolDias(inst, p1, td, new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 3), 1, t0.AddHours(2)), 1);
        var cancelada = (await repo.ObtenerAsync(inst, s3))!;
        cancelada.Estado = EstadoSolicitudPermiso.Cancelada;
        await repo.ActualizarAsync(cancelada, "solicitud_permiso_cancelacion", 1);

        var (items, total) = await repo.BandejaAsync(inst, [u1], null, 1, 20);
        Assert.Equal(1, total);
        var it = Assert.Single(items);
        Assert.Equal(s1, it.Id);
        Assert.Equal("Ana Mora", it.PersonaNombre);
        Assert.Equal(u1, it.UnidadId);
        Assert.Equal(new DateOnly(2026, 7, 6), it.FechaInicio);
        Assert.Equal(new DateOnly(2026, 7, 8), it.FechaFin);
        Assert.Equal(UnidadMedidaPermiso.Dias, it.Unidad);
        Assert.Equal("Tipo BDI", it.TipoNombre);

        var (todos, totalTodos) = await repo.BandejaAsync(inst, [], AlcanceVisible.Total, 1, 20);
        Assert.Equal(2, totalTodos);
        Assert.Equal([s1, s2], todos.Select(x => x.Id).ToArray());
        var h = todos[1];
        Assert.Equal(new DateOnly(2026, 7, 9), h.FechaInicio);
        Assert.Null(h.FechaFin);
        Assert.Equal(UnidadMedidaPermiso.Horas, h.Unidad);
        Assert.Equal(2m, h.Cantidad);

        var (pag, totalPag) = await repo.BandejaAsync(inst, [], AlcanceVisible.Total, 2, 1);
        Assert.Equal(2, totalPag);
        Assert.Equal(s2, Assert.Single(pag).Id);

        var (union, _) = await repo.BandejaAsync(inst, [u1], new AlcanceVisible(new HashSet<long> { u2 }), 1, 20);
        Assert.Equal(2, union.Count);

        var (vacio, totalVacio) = await repo.BandejaAsync(inst, [], null, 1, 20);
        Assert.Empty(vacio);
        Assert.Equal(0, totalVacio);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_tipos_ni_solicitudes_via_rol_de_app()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("prm-iso-a");
        var b = await datos.Institucion("prm-iso-b");
        var (unidad, persona) = await Sembrar(datos, a, "iso");
        long tipoId, id;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            tipoId = await new TipoPermisoRepositorio(dbA).CrearAsync(Tipo(a, "ISO", tope: 5), 1);
            id = await new SolicitudPermisoRepositorio(dbA).CrearAsync(SolDias(a, persona, tipoId, new DateOnly(2026, 9, 7), new DateOnly(2026, 9, 9), 3), 1);
            Assert.Equal(3m, await new SolicitudPermisoRepositorio(dbA).ConsumoAnualAsync(a, persona, tipoId, 2026));
        }

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        var tiposB = new TipoPermisoRepositorio(dbB);
        var repoB = new SolicitudPermisoRepositorio(dbB);
        Assert.Null(await tiposB.ObtenerAsync(a, tipoId));
        Assert.Empty(await tiposB.ListarAsync(a, false));
        Assert.Null(await repoB.ObtenerAsync(a, id));
        Assert.Empty(await repoB.ListarDePersonaAsync(a, persona));
        Assert.Equal(0m, await repoB.ConsumoAnualAsync(a, persona, tipoId, 2026));
        Assert.False(await repoB.SolapaAsync(a, persona, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), null, null, null));
        Assert.Empty((await repoB.BandejaAsync(a, [unidad], AlcanceVisible.Total, 1, 20)).Items);
        Assert.Empty(await dbB.TiposPermiso.ToListAsync());
        Assert.Empty(await dbB.SolicitudesPermiso.ToListAsync());
    }
}
