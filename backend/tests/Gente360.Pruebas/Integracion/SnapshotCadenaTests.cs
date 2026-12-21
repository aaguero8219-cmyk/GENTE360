using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Organigrama;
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
}
