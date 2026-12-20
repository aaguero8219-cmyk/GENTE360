using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 11: al aplicar una accion de personal el nombramiento destino OCUPA una plaza (espeja el alta de T4). Debe
/// exigir plaza destino (400 al proponer), validar al aplicar (Activa + calce Unidad/Clase/Jornada, NO la condicion,
/// misma institucion) -> PlazaInvalidaAlAplicar, delegar la ocupacion exclusiva a la base -> PlazaOcupadaAlAplicar
/// (409), y en ambos rechazos revertir la transaccion dejando el nombramiento vigente SIN cerrar.
/// </summary>
public class AccionPlazaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Efectiva = new(2027, 1, 1);

    private record AccionAlta(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);
    private record SolDto(long Id, long PersonaId, string Estado, int NivelActual, long SolicitadoPor,
        DateOnly FechaEfectiva, string? NumeroAccionPersonal, long? NombramientoResultanteId);
    private record PasoAlta(int Orden, long AprobadorPersonaId);
    private record IdDto(long Id);

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hija, long Otra, long Jefe, HttpClient ClienteJefe,
        long Sub, long Ap1, HttpClient ClienteAp1, HttpClient Admin);

    private static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "apl-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long personaId, long? unidad, DateOnly desde, DateOnly? hasta,
        string clase = "P1", string jornada = "Tiempo completo", long? plazaId = null, Condicion condicion = Condicion.Propiedad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = personaId, Puesto = "Profesional", Clase = clase, UnidadId = unidad,
            Jornada = jornada, Condicion = condicion, VigenciaDesde = desde, VigenciaHasta = hasta,
            PlazaId = plazaId, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<long> SembrarPlaza(DatosTenant d, long inst, string numero, long? unidad,
        string clase = "P2", string jornada = "Medio tiempo", EstadoPlaza estado = EstadoPlaza.Activa, Condicion condicion = Condicion.Propiedad)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = clase, Jornada = jornada, UnidadId = unidad,
            Condicion = condicion, Estado = estado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var jefe = await Persona(d, inst, "jefe", raiz);
        await Nombrar(d, inst, jefe, raiz, new DateOnly(2020, 1, 1), null); // el alcance del proponente sale de su vigente
        var sub = await Persona(d, inst, "sub", hija);
        var ap1 = await Persona(d, inst, "ap1", otra);
        var cJefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", jefe), inst);
        var cAp1 = d.Cliente(await d.UsuarioPoblacion(inst, "ap1@" + codigo + ".test", ap1), inst);
        var admin = d.Cliente(await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);
        return new Mundo(d, inst, raiz, hija, otra, jefe, cJefe, sub, ap1, cAp1, admin);
    }

    private static async Task<long> TipoTraslado(Mundo m, params (int Orden, long Persona)[] pasos)
    {
        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ar = await m.Admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena " + sufijo });
        Assert.Equal(HttpStatusCode.Created, ar.StatusCode);
        var aprob = (await ar.Content.ReadFromJsonAsync<IdDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await m.Admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos",
            pasos.Select(p => new PasoAlta(p.Orden, p.Persona)).ToArray())).StatusCode);
        var tr = await m.Admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Traslado " + sufijo, codigo = "TRA-" + sufijo, clase = "Traslado", tipoAprobacionId = aprob });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        return (await tr.Content.ReadFromJsonAsync<IdDto>())!.Id;
    }

    // El destino de un traslado en estas pruebas: unidad Otra, clase P2, jornada Medio tiempo, condicion Interino.
    private AccionAlta Traslado(Mundo m, long tipo, long? plaza) =>
        new(m.Sub, tipo, "Analista", "P2", m.Otra, "Medio tiempo", "Interino", Efectiva, "AP-2027-001", null, plaza);

    private static async Task<SolDto> Proponer(Mundo m, long tipo, long? plaza)
    {
        var r = await m.ClienteJefe.PostAsJsonAsync("/acciones-personal", new AccionAlta(
            m.Sub, tipo, "Analista", "P2", m.Otra, "Medio tiempo", "Interino", Efectiva, "AP-2027-001", null, plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<SolDto>())!;
    }

    [Fact]
    public async Task Aplicar_con_plaza_destino_valida_ocupa_la_plaza_y_libera_la_de_origen()
    {
        var m = await Preparar("apl-ok");
        var origen = await SembrarPlaza(m.D, m.Inst, "P-ORIG", m.Hija, "P1", "Tiempo completo");
        await Nombrar(m.D, m.Inst, m.Sub, m.Hija, new DateOnly(2020, 1, 1), null, plazaId: origen); // el vigente ocupa la plaza de origen
        var destino = await SembrarPlaza(m.D, m.Inst, "P-DEST", m.Otra); // calza Otra/P2/Medio tiempo
        var tipo = await TipoTraslado(m, (1, m.Ap1));
        var s = await Proponer(m, tipo, destino);

        Assert.Equal(HttpStatusCode.OK, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);

        await using var db = m.D.Admin();
        var noms = await db.Nombramientos.Where(n => n.PersonaId == m.Sub).OrderBy(n => n.VigenciaDesde).ToListAsync();
        Assert.Equal(2, noms.Count);
        Assert.Equal(origen, noms[0].PlazaId);
        Assert.Equal(Efectiva, noms[0].VigenciaHasta);   // el vigente quedo cerrado a la fecha efectiva
        Assert.Equal(destino, noms[1].PlazaId);          // el nuevo OCUPA la plaza destino
        Assert.Equal(Efectiva, noms[1].VigenciaDesde);

        // la plaza de origen quedo vacante a partir de la fecha efectiva: otra persona puede ocuparla sin chocar.
        var reemplazo = await Persona(m.D, m.Inst, "reemplazo", m.Hija);
        await Nombrar(m.D, m.Inst, reemplazo, m.Hija, Efectiva, null, plazaId: origen);
    }

    [Fact]
    public async Task Plaza_destino_ocupada_es_PlazaOcupada_409_y_la_tx_revierte_el_vigente_abierto()
    {
        var m = await Preparar("apl-ocu");
        await Nombrar(m.D, m.Inst, m.Sub, m.Hija, new DateOnly(2020, 1, 1), null); // vigente sin plaza
        var destino = await SembrarPlaza(m.D, m.Inst, "P-DEST", m.Otra);
        var ocupante = await Persona(m.D, m.Inst, "ocupa", m.Otra);
        await Nombrar(m.D, m.Inst, ocupante, m.Otra, new DateOnly(2020, 1, 1), null, clase: "P2", jornada: "Medio tiempo", plazaId: destino);
        var tipo = await TipoTraslado(m, (1, m.Ap1));
        var s = await Proponer(m, tipo, destino);

        Assert.Equal(HttpStatusCode.Conflict, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);

        await using var db = m.D.Admin();
        var noms = await db.Nombramientos.Where(n => n.PersonaId == m.Sub).OrderBy(n => n.VigenciaDesde).ToListAsync();
        Assert.Single(noms);                // no se creo el destino
        Assert.Null(noms[0].VigenciaHasta); // el vigente NO se cerro (la tx se revirtio)
        var sol = await db.SolicitudesAccionPersonal.SingleAsync(x => x.Id == s.Id);
        Assert.Equal(EstadoSolicitudAccion.EnAprobacion, sol.Estado);
        Assert.Null(sol.NombramientoResultanteId);
    }

    [Fact]
    public async Task Plaza_destino_invalida_es_PlazaInvalida_409_y_deja_el_vigente_abierto()
    {
        var m = await Preparar("apl-inv");
        await Nombrar(m.D, m.Inst, m.Sub, m.Hija, new DateOnly(2020, 1, 1), null);
        var tipo = await TipoTraslado(m, (1, m.Ap1));

        // inexistente
        await RechazaPorPlazaInvalida(m, tipo, 999999);
        // inactiva (congelada) aunque calce
        var congelada = await SembrarPlaza(m.D, m.Inst, "P-CONG", m.Otra, estado: EstadoPlaza.Congelada);
        await RechazaPorPlazaInvalida(m, tipo, congelada);
        // eliminada
        var eliminada = await SembrarPlaza(m.D, m.Inst, "P-ELIM", m.Otra, estado: EstadoPlaza.Eliminada);
        await RechazaPorPlazaInvalida(m, tipo, eliminada);
        // no calza: jornada distinta
        var jornada = await SembrarPlaza(m.D, m.Inst, "P-JOR", m.Otra, jornada: "Tiempo completo");
        await RechazaPorPlazaInvalida(m, tipo, jornada);
        // no calza: unidad distinta
        var unidad = await SembrarPlaza(m.D, m.Inst, "P-UNI", m.Hija);
        await RechazaPorPlazaInvalida(m, tipo, unidad);
    }

    private async Task RechazaPorPlazaInvalida(Mundo m, long tipo, long plaza)
    {
        var s = await Proponer(m, tipo, plaza);
        Assert.Equal(HttpStatusCode.Conflict, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);

        await using var db = m.D.Admin();
        var noms = await db.Nombramientos.Where(n => n.PersonaId == m.Sub).ToListAsync();
        Assert.Single(noms);                // nunca se creo un destino
        Assert.Null(noms[0].VigenciaHasta); // el vigente sigue abierto
        var sol = await db.SolicitudesAccionPersonal.SingleAsync(x => x.Id == s.Id);
        Assert.Equal(EstadoSolicitudAccion.EnAprobacion, sol.Estado);
    }

    [Fact]
    public async Task Proponer_sin_plaza_destino_da_400()
    {
        var m = await Preparar("apl-sinp");
        await Nombrar(m.D, m.Inst, m.Sub, m.Hija, new DateOnly(2020, 1, 1), null);
        var tipo = await TipoTraslado(m, (1, m.Ap1));
        var r = await m.ClienteJefe.PostAsJsonAsync("/acciones-personal", Traslado(m, tipo, null));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
