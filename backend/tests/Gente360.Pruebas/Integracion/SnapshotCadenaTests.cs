using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Vacaciones;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Gente360.Pruebas.Integracion.VacSiembra;

namespace Gente360.Pruebas.Integracion;

/// <summary>Snapshot append-only de la cadena resuelta al aprobar vacaciones/permisos (Inc 21).</summary>
public class SnapshotCadenaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private async Task<(DatosTenant D, long Inst, long Solicitud, HttpClient Aprobador)> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var p = await VacSiembra.Persona(d, inst, codigo + "-h", h);
        var sol = await VacSiembra.Solicitud(d, inst, p, Lun, Vie, 5);
        var ap = await VacSiembra.Persona(d, inst, codigo + "-ap", null, false);
        await VacSiembra.Aprobador(d, inst, r, ap);
        var u = await d.UsuarioPoblacion(inst, codigo + "-ap@a.test", ap);
        return (d, inst, sol, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Aprobar_vacaciones_persiste_snapshot_y_el_GET_lo_devuelve()
    {
        var (d, inst, sol, c) = await Armar("snap-vac");
        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/vacaciones/{sol}/aprobar")).StatusCode);

        await using var db = d.Admin();
        var s = await db.SnapshotsCadenaAprobacion.SingleAsync(x => x.InstitucionId == inst && x.EntidadId == sol);
        Assert.Equal("vacaciones", s.EntidadTipo);
        Assert.False(string.IsNullOrWhiteSpace(s.CadenaJson));

        var admin = d.Cliente(await d.Usuario(inst, "v@snap-vac.test", permisos: ("organigrama", "ver")), inst);
        var r = await admin.GetAsync($"/organigrama/snapshots?entidadTipo=vacaciones&entidadId={sol}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var arr = (await r.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        Assert.Single(arr);
        Assert.Equal(sol, arr[0].GetProperty("entidadId").GetInt64());
    }

    [Fact]
    public async Task Tabla_es_append_only_para_el_rol_de_la_app()
    {
        var (d, inst, sol, c) = await Armar("snap-ao");
        await c.PostAprobarAsync($"/vacaciones/{sol}/aprobar");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        await Assert.ThrowsAnyAsync<Exception>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE snapshot_cadena_aprobacion SET cadena_json = 'x'"));
        await using var db2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        await Assert.ThrowsAnyAsync<Exception>(() =>
            db2.Database.ExecuteSqlRawAsync("DELETE FROM snapshot_cadena_aprobacion"));
    }

    // --- Fix round 1 ---

    private sealed class RepoQueFalla : ISnapshotCadenaRepositorio
    {
        public Task GuardarAsync(long inst, long usuarioId, string entidadTipo, long entidadId, CadenaAprobacionResuelta cadena, DateOnly fecha, CancellationToken ct) =>
            throw new InvalidOperationException("fallo simulado del snapshot");
        public Task<IReadOnlyList<SnapshotCadenaAprobacion>> ListarAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SnapshotCadenaAprobacion>>([]);
    }

    private sealed class FabricaSnapshotFalla(string cadenaApp) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Gente360"] = cadenaApp, ["Almacen:Ruta"] = FabricaApi.RutaAlmacen }));
            builder.ConfigureTestServices(sv =>
            {
                sv.AddAuthentication(EsquemaPrueba.Nombre).AddScheme<AuthenticationSchemeOptions, EsquemaPrueba>(EsquemaPrueba.Nombre, _ => { });
                sv.AddScoped<ISnapshotCadenaRepositorio, RepoQueFalla>();
            });
        }
    }

    [Fact]
    public async Task Fallo_del_snapshot_no_rompe_la_aprobacion_y_queda_en_bitacora()
    {
        var (d, inst, sol, _) = await Armar("snap-fail");
        var apDesign = await ObtenerAprobador(d, inst, "snap-fail");
        var c = new FabricaSnapshotFalla(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", apDesign.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/vacaciones/{sol}/aprobar")).StatusCode);

        await using var db = d.Admin();
        Assert.Equal(EstadoSolicitud.Aprobada, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == sol)).Estado);
        Assert.False(await db.SnapshotsCadenaAprobacion.AnyAsync(x => x.InstitucionId == inst && x.EntidadId == sol));
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "snapshot_cadena_fallido" && b.EntidadId == sol.ToString() && b.InstitucionId == inst));
    }

    private static async Task<long> ObtenerAprobador(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        return await db.Usuarios.Where(u => u.InstitucionId == inst && u.Correo == codigo + "-ap@a.test").Select(u => u.Id).SingleAsync();
    }

    [Fact]
    public async Task Guardar_fallido_no_deja_entidad_Added_en_el_contexto_compartido()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("snap-trk");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new Gente360.Infraestructura.Organigrama.SnapshotCadenaRepositorio(db);
        var cadena = new CadenaAprobacionResuelta("vacaciones", 1, new DateOnly(2027, 1, 1), [], true);

        await Assert.ThrowsAnyAsync<Exception>(() => repo.GuardarAsync(inst, 1, new string('x', 60), 1, cadena, new DateOnly(2027, 1, 1), default));

        Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State == EntityState.Added);
    }

    [Fact]
    public async Task Aprobar_permiso_persiste_snapshot_con_tipo_permisos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("snap-per");
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var p = await VacSiembra.Persona(d, inst, "snap-per-h", h, conPrograma: false);
        long sol;
        await using (var db0 = d.Admin())
        {
            var t = new TipoPermiso { InstitucionId = inst, Nombre = "Tcg", Codigo = "CG", ConGoce = true, AfectaAntiguedad = false, UnidadMedida = UnidadMedidaPermiso.Dias, TopeAnual = 20, Activo = true };
            db0.TiposPermiso.Add(t);
            await db0.SaveChangesAsync();
            var s = new SolicitudPermiso { InstitucionId = inst, PersonaId = p, TipoPermisoId = t.Id, FechaDesde = Lun, FechaHasta = Vie, Cantidad = 5,
                Estado = EstadoSolicitudPermiso.Solicitada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow };
            db0.SolicitudesPermiso.Add(s);
            await db0.SaveChangesAsync();
            sol = s.Id;
        }
        var ap = await VacSiembra.Persona(d, inst, "snap-per-ap", null, false);
        await VacSiembra.Aprobador(d, inst, r, ap);
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "snap-per-ap@a.test", ap), inst);

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);

        await using var db = d.Admin();
        var snap = await db.SnapshotsCadenaAprobacion.SingleAsync(x => x.InstitucionId == inst && x.EntidadId == sol);
        Assert.Equal("permisos", snap.EntidadTipo);
        Assert.Contains("\"tramite\":\"permisos\"", snap.CadenaJson);
        Assert.DoesNotContain("\"rol\":0", snap.CadenaJson);
    }

    [Fact]
    public async Task GET_snapshots_no_filtra_ajenos_y_exige_permiso()
    {
        var (d, inst, sol, c) = await Armar("snap-iso");
        await c.PostAprobarAsync($"/vacaciones/{sol}/aprobar");

        var otra = await d.Institucion("snap-iso-otra");
        var ajeno = d.Cliente(await d.Usuario(otra, "v@snap-iso-otra.test", permisos: ("organigrama", "ver")), otra);
        var r = await ajeno.GetAsync($"/organigrama/snapshots?entidadTipo=vacaciones&entidadId={sol}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Empty((await r.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());

        // Aprobador sin organigrama.ver ni admin: 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/organigrama/snapshots?entidadTipo=vacaciones&entidadId={sol}")).StatusCode);
    }

    [Fact]
    public async Task Boleta_hija_de_reintegro_no_genera_snapshot()
    {
        var d = new DatosTenant(pg);
        const string codigo = "snap-hija";
        var inst = await d.Institucion(codigo);
        var unidad = await VacSiembra.Unidad(d, inst, "U", null);
        var persona = await VacSiembra.Persona(d, inst, codigo, unidad);
        var yo = d.Cliente(await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona), inst);
        var apr = await VacSiembra.Persona(d, inst, codigo + "-ap", null, false);
        await VacSiembra.Aprobador(d, inst, unidad, apr);
        var ap = d.Cliente(await d.UsuarioPoblacion(inst, "ap@" + codigo + ".test", apr), inst);

        var rm = await yo.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto([new VacSiembra.DiaDto(Lun, 1m)]));
        Assert.Equal(HttpStatusCode.Created, rm.StatusCode);
        var madre = (await rm.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await ap.PostAprobarAsync($"/vacaciones/{madre}/aprobar")).StatusCode);
        var rh = await yo.PostAsJsonAsync($"/me/vacaciones/{madre}/reintegro", new VacSiembra.AltaDto([new VacSiembra.DiaDto(Lun, 1m)]));
        Assert.Equal(HttpStatusCode.Created, rh.StatusCode);
        var hija = (await rh.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await ap.PostAprobarAsync($"/vacaciones/{hija}/aprobar")).StatusCode);

        await using var db = d.Admin();
        Assert.True(await db.SnapshotsCadenaAprobacion.AnyAsync(x => x.InstitucionId == inst && x.EntidadId == madre));
        Assert.False(await db.SnapshotsCadenaAprobacion.AnyAsync(x => x.InstitucionId == inst && x.EntidadId == hija));
    }
}
