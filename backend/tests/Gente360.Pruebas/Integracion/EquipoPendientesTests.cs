using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Vista de jefatura (Inc 10): bandeja consolidada. Es una FUSION DE LECTURA de las 3 bandejas por tipo, cada una con su propio
/// contexto de aprobador: nunca amplia ni oculta lo que cada bandeja le mostraria al actor (ruling R3).
/// </summary>
public class EquipoPendientesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Pend(string Tipo, long Id, long PersonaId, string PersonaNombre, long? UnidadId, string Resumen, DateTimeOffset FechaCreacion);
    private record PagPend(List<Pend> Items, int Total, int Pagina, int Tamano);
    private record IdItem(long Id);
    private record Bandeja(List<IdItem> Items, int Total);
    private record IdDto(long Id);
    private record PasoAlta(int Orden, long AprobadorPersonaId);
    private record AccionAlta(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, long? PlazaIdDestino = null);

    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private sealed record Mundo(DatosTenant D, long Inst, long H, long PSub, long SolVacH, long SolPerH, long SolVacO, long SolPerO,
        long Accion, HttpClient Desig, HttpClient Ap1C, HttpClient Ajeno, HttpClient Central, HttpClient Admin);

    private static async Task<long> Tipo(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var t = new TipoPermiso
        {
            InstitucionId = inst, Nombre = "Tipo " + codigo, Codigo = codigo, ConGoce = true,
            UnidadMedida = UnidadMedidaPermiso.Dias, TopeAnual = 20, Activo = true,
        };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static async Task<long> SolPermiso(DatosTenant d, long inst, long persona, long tipo)
    {
        await using var db = d.Admin();
        var s = new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = persona, TipoPermisoId = tipo, FechaDesde = Lun, FechaHasta = Vie, Cantidad = 5,
            Estado = EstadoSolicitudPermiso.Solicitada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesPermiso.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long persona, long unidad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "Profesional", Clase = "P1", UnidadId = unidad,
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task Fechar(DatosTenant d, long vac, long per, DateTimeOffset fVac, DateTimeOffset fPer)
    {
        await using var db = d.Admin();
        (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == vac)).FechaCreacion = fVac;
        (await db.SolicitudesPermiso.SingleAsync(x => x.Id == per)).FechaCreacion = fPer;
        await db.SaveChangesAsync();
    }

    // R -> H, O aparte. pSub (en H) y pOtro (en O) con vacaciones+permiso pendientes. Una accion de personal sobre pSub con ap1 en nivel 1.
    // Desig = aprobador designado de H. Ap1C = primer nivel de la cadena de la accion. Ajeno = sin autoridad.
    // Central = vacaciones.aprobar + permisos.aprobar con poblacion propia (R y descendientes), sin designacion.
    // Todos con personas.ver (el grupo /equipo lo exige).
    private async Task<Mundo> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var o = await VacSiembra.Unidad(d, inst, "O", null);
        var pSub = await VacSiembra.Persona(d, inst, codigo + "-sub", h, false);
        var pOtro = await VacSiembra.Persona(d, inst, codigo + "-otro", o, false);
        await Nombrar(d, inst, pSub, h);
        var tipo = await Tipo(d, inst, "T" + codigo);
        var solVacH = await VacSiembra.Solicitud(d, inst, pSub, Lun, Vie, 5);
        var solPerH = await SolPermiso(d, inst, pSub, tipo);
        var solVacO = await VacSiembra.Solicitud(d, inst, pOtro, Lun, Vie, 5);
        var solPerO = await SolPermiso(d, inst, pOtro, tipo);

        var pDesig = await VacSiembra.Persona(d, inst, codigo + "-desig", o, false);
        await VacSiembra.Aprobador(d, inst, h, pDesig);
        var pAp1 = await VacSiembra.Persona(d, inst, codigo + "-ap1", o, false);
        var pJefe = await VacSiembra.Persona(d, inst, codigo + "-jefe", r, false);
        await Nombrar(d, inst, pJefe, r);
        var pAjeno = await VacSiembra.Persona(d, inst, codigo + "-ajeno", o, false);
        var pCentral = await VacSiembra.Persona(d, inst, codigo + "-central", r, false);
        await Nombrar(d, inst, pCentral, r);

        var ver = ("personas", "ver");
        var desig = d.Cliente(await d.UsuarioPoblacion(inst, "desig@" + codigo + ".test", pDesig, ver), inst);
        var ap1C = d.Cliente(await d.UsuarioPoblacion(inst, "ap1@" + codigo + ".test", pAp1, ver), inst);
        var ajeno = d.Cliente(await d.UsuarioPoblacion(inst, "ajeno@" + codigo + ".test", pAjeno, ver), inst);
        var central = d.Cliente(await d.UsuarioPoblacion(inst, "central@" + codigo + ".test", pCentral, ver,
            ("vacaciones", "aprobar"), ("permisos", "aprobar")), inst);
        var jefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", pJefe, ver), inst);
        var admin = d.Cliente(await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);

        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ar = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena " + sufijo });
        Assert.Equal(HttpStatusCode.Created, ar.StatusCode);
        var aprob = (await ar.Content.ReadFromJsonAsync<IdDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos",
            new[] { new PasoAlta(1, pAp1) })).StatusCode);
        var tr = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Traslado " + sufijo, codigo = "TRA-" + sufijo, clase = "Traslado", tipoAprobacionId = aprob });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        var tipoAccion = (await tr.Content.ReadFromJsonAsync<IdDto>())!.Id;
        long plazaDestino;
        await using (var db = d.Admin())
        {
            var pl = new Plaza
            {
                InstitucionId = inst, Numero = "P-" + sufijo, Clase = "P2", Jornada = "Medio tiempo", UnidadId = o,
                Condicion = Condicion.Propiedad, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(pl);
            await db.SaveChangesAsync();
            plazaDestino = pl.Id;
        }
        var pr = await jefe.PostAsJsonAsync("/acciones-personal",
            new AccionAlta(pSub, tipoAccion, "Analista", "P2", o, "Medio tiempo", "Interino", new DateOnly(2027, 1, 1), "AP-2027-001", plazaDestino));
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var accion = (await pr.Content.ReadFromJsonAsync<IdDto>())!.Id;

        return new Mundo(d, inst, h, pSub, solVacH, solPerH, solVacO, solPerO, accion, desig, ap1C, ajeno, central, admin);
    }

    private static async Task<PagPend> Consolidado(HttpClient c, string q = "") =>
        (await c.GetFromJsonAsync<PagPend>("/equipo/pendientes" + q))!;

    // Ids de una bandeja por tipo, o vacio si el endpoint por tipo se la niega (403) al actor.
    private static async Task<List<long>> IdsOVacio(HttpClient c, string ruta)
    {
        var r = await c.GetAsync(ruta);
        if (r.StatusCode == HttpStatusCode.Forbidden) return [];
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<Bandeja>())!.Items.Select(i => i.Id).ToList();
    }

    private static List<long> De(PagPend p, string tipo) => p.Items.Where(i => i.Tipo == tipo).Select(i => i.Id).OrderBy(x => x).ToList();

    // (a) aprobador designado de una unidad: ve vacaciones y permisos de esa unidad (y de nadie mas).
    [Fact]
    public async Task Aprobador_designado_ve_vacaciones_y_permisos_de_su_unidad()
    {
        var m = await Armar("ep-desig");
        var p = await Consolidado(m.Desig);

        Assert.Equal([m.SolVacH], De(p, "vacaciones"));
        Assert.Equal([m.SolPerH], De(p, "permiso"));
        Assert.Empty(De(p, "accion"));
        Assert.Equal(2, p.Total);
        var vac = p.Items.Single(i => i.Tipo == "vacaciones");
        Assert.Equal(m.PSub, vac.PersonaId);
        Assert.Equal(m.H, vac.UnidadId);
        Assert.False(string.IsNullOrWhiteSpace(vac.Resumen));
        Assert.False(string.IsNullOrWhiteSpace(p.Items.Single(i => i.Tipo == "permiso").Resumen));
    }

    // (b) el aprobador del nivel actual de una accion la ve en el consolidado.
    [Fact]
    public async Task Aprobador_del_nivel_actual_de_una_accion_la_ve()
    {
        var m = await Armar("ep-accion");
        var p = await Consolidado(m.Ap1C);

        var a = Assert.Single(p.Items);
        Assert.Equal("accion", a.Tipo);
        Assert.Equal(m.Accion, a.Id);
        Assert.Equal(m.PSub, a.PersonaId);
        Assert.Contains("nivel 1", a.Resumen);
    }

    // (c) EXACTAMENTE lo que cada bandeja por tipo le mostraria: ni amplia ni oculta, para cada tipo de actor.
    [Fact]
    public async Task Consolidado_es_exactamente_la_union_de_las_3_bandejas_por_tipo()
    {
        var m = await Armar("ep-union");
        foreach (var (nombre, c) in new[] { ("desig", m.Desig), ("ap1", m.Ap1C), ("ajeno", m.Ajeno), ("central", m.Central), ("admin", m.Admin) })
        {
            var p = await Consolidado(c);
            var vac = (await IdsOVacio(c, "/vacaciones/bandeja")).OrderBy(x => x).ToList();
            var per = (await IdsOVacio(c, "/permisos/bandeja")).OrderBy(x => x).ToList();
            var acc = (await IdsOVacio(c, "/acciones-personal/bandeja")).OrderBy(x => x).ToList();
            Assert.True(vac.SequenceEqual(De(p, "vacaciones")), "vacaciones de " + nombre);
            Assert.True(per.SequenceEqual(De(p, "permiso")), "permisos de " + nombre);
            Assert.True(acc.SequenceEqual(De(p, "accion")), "acciones de " + nombre);
            Assert.Equal(vac.Count + per.Count + acc.Count, p.Total);
        }
        // Control positivo: el respaldo central (poblacion R) ve H pero no O.
        var central = await Consolidado(m.Central);
        Assert.Contains(m.SolVacH, De(central, "vacaciones"));
        Assert.DoesNotContain(m.SolVacO, De(central, "vacaciones"));
        Assert.Contains(m.SolPerH, De(central, "permiso"));
        Assert.DoesNotContain(m.SolPerO, De(central, "permiso"));
    }

    // (c) actor sin autoridad de ningun tipo: lista vacia (no 403).
    [Fact]
    public async Task Actor_sin_autoridad_obtiene_lista_vacia()
    {
        var m = await Armar("ep-ajeno");
        var r = await m.Ajeno.GetAsync("/equipo/pendientes");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var p = (await r.Content.ReadFromJsonAsync<PagPend>())!;
        Assert.Empty(p.Items);
        Assert.Equal(0, p.Total);
    }

    // (d) orden por fecha de creacion descendente mezclando tipos; la paginacion es sobre la lista fusionada.
    [Fact]
    public async Task Ordena_por_fecha_desc_y_pagina_sobre_el_merge()
    {
        var m = await Armar("ep-orden");
        var t0 = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        await Fechar(m.D, m.SolVacH, m.SolPerH, t0.AddDays(2), t0.AddDays(5)); // el permiso es mas reciente que las vacaciones
        var p = await Consolidado(m.Central);

        var fechas = p.Items.Select(i => i.FechaCreacion).ToList();
        Assert.True(fechas.SequenceEqual(fechas.OrderByDescending(f => f)));
        var ordenPermisoVac = p.Items.FindIndex(i => i.Tipo == "permiso" && i.Id == m.SolPerH)
            < p.Items.FindIndex(i => i.Tipo == "vacaciones" && i.Id == m.SolVacH);
        Assert.True(ordenPermisoVac);

        var pag1 = await Consolidado(m.Central, "?pagina=1&tamano=1");
        var pag2 = await Consolidado(m.Central, "?pagina=2&tamano=1");
        Assert.Single(pag1.Items);
        Assert.Single(pag2.Items);
        Assert.Equal(p.Total, pag1.Total);
        Assert.Equal((p.Items[0].Tipo, p.Items[0].Id), (pag1.Items[0].Tipo, pag1.Items[0].Id));
        Assert.Equal((p.Items[1].Tipo, p.Items[1].Id), (pag2.Items[0].Tipo, pag2.Items[0].Id));
        Assert.Equal(2, pag2.Pagina);
    }

    // (e) aislamiento: con autoridad en la institucion A no se ve nada de B (ni siquiera el admin de A).
    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var a = await Armar("ep-aisl-a");
        var b = await Armar("ep-aisl-b");
        foreach (var c in new[] { a.Desig, a.Central, a.Admin, a.Ap1C })
        {
            var p = await Consolidado(c);
            Assert.DoesNotContain(p.Items, i => i.Tipo == "vacaciones" && (i.Id == b.SolVacH || i.Id == b.SolVacO));
            Assert.DoesNotContain(p.Items, i => i.Tipo == "permiso" && (i.Id == b.SolPerH || i.Id == b.SolPerO));
            Assert.DoesNotContain(p.Items, i => i.Tipo == "accion" && i.Id == b.Accion);
        }
        Assert.Equal(2, (await Consolidado(a.Desig)).Total);
    }
}
