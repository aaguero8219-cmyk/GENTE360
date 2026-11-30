using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Repo de solicitudes de vacaciones ejercido con el rol de la app (RLS real).</summary>
public class SolicitudVacacionesRepoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static SolicitudVacaciones Sol(long inst, long persona, DateOnly desde, DateOnly hasta, int dias, DateTimeOffset? creada = null) => new()
    {
        InstitucionId = inst, PersonaId = persona, FechaDesde = desde, FechaHasta = hasta, DiasHabiles = dias,
        SolicitadoPor = 1, FechaCreacion = creada ?? DateTimeOffset.UtcNow,
    };

    private static async Task<(long Unidad, long Persona)> Sembrar(DatosTenant d, long inst, string sufijo, string? apellido2 = null)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "U" + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "svr-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", SegundoApellido = apellido2, Estado = EstadoPersona.Activo, UnidadId = u.Id,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return (u.Id, p.Id);
    }

    [Fact]
    public async Task Reservado_suma_solicitada_y_aprobada_y_excluye_canceladas_con_bitacora()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("svr-res");
        var (_, persona) = await Sembrar(datos, inst, "res");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudVacacionesRepositorio(db);

        var a = await repo.CrearAsync(Sol(inst, persona, new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 6), 5), 1);
        var b = await repo.CrearAsync(Sol(inst, persona, new DateOnly(2026, 4, 6), new DateOnly(2026, 4, 8), 3), 1);
        var c = await repo.CrearAsync(Sol(inst, persona, new DateOnly(2026, 5, 4), new DateOnly(2026, 5, 8), 5), 1);
        Assert.Equal(13, await repo.ReservadoAsync(inst, persona));

        var sb = (await repo.ObtenerAsync(inst, b))!;
        sb.Estado = EstadoSolicitud.Aprobada;
        await repo.ActualizarEstadoAsync(sb, "solicitud_vacaciones_aprobacion", 2);
        Assert.Equal(13, await repo.ReservadoAsync(inst, persona));

        var sc = (await repo.ObtenerAsync(inst, c))!;
        sc.Estado = EstadoSolicitud.Cancelada;
        await repo.ActualizarEstadoAsync(sc, "solicitud_vacaciones_cancelacion", 1);
        Assert.Equal(8, await repo.ReservadoAsync(inst, persona));

        var lista = await repo.ListarPorPersonaAsync(inst, persona);
        Assert.Equal(3, lista.Count);
        Assert.Equal(lista.OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).Select(x => x.Id), lista.Select(x => x.Id));

        await using var admin = datos.Admin();
        var acciones = await admin.Bitacora.Where(x => x.InstitucionId == inst && x.Entidad == "solicitudvacaciones").Select(x => x.Accion).ToListAsync();
        Assert.Equal(3, acciones.Count(x => x == "solicitud_vacaciones_alta"));
        Assert.Contains("solicitud_vacaciones_aprobacion", acciones);
        Assert.Contains("solicitud_vacaciones_cancelacion", acciones);
        Assert.NotEqual(0, a);
    }

    [Fact]
    public async Task Solapa_detecta_traslape_y_permite_excluir_por_id()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("svr-sol");
        var (_, persona) = await Sembrar(datos, inst, "sol");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudVacacionesRepositorio(db);
        var id = await repo.CrearAsync(Sol(inst, persona, new DateOnly(2026, 6, 8), new DateOnly(2026, 6, 12), 5), 1);

        Assert.True(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 20), null));
        Assert.True(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 8), null));
        Assert.False(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 20), id));
        Assert.False(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 13), new DateOnly(2026, 6, 20), null));

        var s = (await repo.ObtenerAsync(inst, id))!;
        s.Estado = EstadoSolicitud.Rechazada;
        await repo.ActualizarEstadoAsync(s, "solicitud_vacaciones_rechazo", 2);
        Assert.False(await repo.SolapaAsync(inst, persona, new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 20), null));
    }

    [Fact]
    public async Task Bandeja_filtra_por_unidades_designadas_o_alcance_central()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("svr-ban");
        var (u1, p1) = await Sembrar(datos, inst, "ban1", "Rojas");
        var (u2, p2) = await Sembrar(datos, inst, "ban2");
        var t0 = DateTimeOffset.UtcNow.AddHours(-3);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SolicitudVacacionesRepositorio(db);
        var s1 = await repo.CrearAsync(Sol(inst, p1, new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 8), 3, t0), 1);
        var s2 = await repo.CrearAsync(Sol(inst, p2, new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 8), 3, t0.AddHours(1)), 1);
        var s3 = await repo.CrearAsync(Sol(inst, p1, new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 3), 1, t0.AddHours(2)), 1);
        var cancelada = (await repo.ObtenerAsync(inst, s3))!;
        cancelada.Estado = EstadoSolicitud.Cancelada;
        await repo.ActualizarEstadoAsync(cancelada, "solicitud_vacaciones_cancelacion", 1);

        var (items, total) = await repo.BandejaAsync(inst, [u1], null, 1, 20);
        Assert.Equal(1, total);
        var it = Assert.Single(items);
        Assert.Equal(s1, it.Id);
        Assert.Equal("Ana Mora Rojas", it.PersonaNombre);
        Assert.Equal(u1, it.UnidadId);

        var (todos, totalTodos) = await repo.BandejaAsync(inst, [], AlcanceVisible.Total, 1, 20);
        Assert.Equal(2, totalTodos);
        Assert.Equal([s1, s2], todos.Select(x => x.Id).ToArray());
        Assert.Equal("Ana Mora", todos[1].PersonaNombre);

        var (pag, totalPag) = await repo.BandejaAsync(inst, [], AlcanceVisible.Total, 2, 1);
        Assert.Equal(2, totalPag);
        Assert.Equal(s2, Assert.Single(pag).Id);

        var (union, _) = await repo.BandejaAsync(inst, [u1], new AlcanceVisible(new HashSet<long> { u2 }), 1, 20);
        Assert.Equal(2, union.Count);

        var (vacio, totalVacio) = await repo.BandejaAsync(inst, [], null, 1, 20);
        Assert.Empty(vacio);
        Assert.Equal(0, totalVacio);
        Assert.Empty((await repo.BandejaAsync(inst, [], AlcanceVisible.Vacio, 1, 20)).Items);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_solicitudes_via_rol_de_app()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("svr-iso-a");
        var b = await datos.Institucion("svr-iso-b");
        var (unidad, persona) = await Sembrar(datos, a, "iso");
        long id;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            id = await new SolicitudVacacionesRepositorio(dbA).CrearAsync(Sol(a, persona, new DateOnly(2026, 9, 7), new DateOnly(2026, 9, 9), 3), 1);
            Assert.Equal(3, await new SolicitudVacacionesRepositorio(dbA).ReservadoAsync(a, persona));
        }

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        var repoB = new SolicitudVacacionesRepositorio(dbB);
        Assert.Null(await repoB.ObtenerAsync(a, id));
        Assert.Empty(await repoB.ListarPorPersonaAsync(a, persona));
        Assert.Equal(0, await repoB.ReservadoAsync(a, persona));
        Assert.False(await repoB.SolapaAsync(a, persona, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), null));
        Assert.Empty((await repoB.BandejaAsync(a, [unidad], AlcanceVisible.Total, 1, 20)).Items);
        Assert.Empty(await dbB.SolicitudesVacaciones.ToListAsync());
    }
}
