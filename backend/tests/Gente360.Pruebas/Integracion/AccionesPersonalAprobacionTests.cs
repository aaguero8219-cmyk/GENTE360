using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Bandeja + aprobacion en cadena + auto-aplicacion (T4). La elegibilidad se evalua por el aprobador del nivel
/// actual (por su persona ligada); el ultimo nivel cierra el nombramiento vigente y crea el nuevo en una transaccion.
/// </summary>
public class AccionesPersonalAprobacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AccionAlta(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);
    private record SolDto(long Id, long PersonaId, string Estado, int NivelActual, long SolicitadoPor,
        DateOnly FechaEfectiva, string? NumeroAccionPersonal, long? NombramientoResultanteId);
    private record PasoDto(int Orden, long AprobadorPersonaId, string Estado);
    private record DetalleDto(SolDto Solicitud, List<PasoDto> Cadena);
    private record PasoAlta(int Orden, long AprobadorPersonaId);
    private record IdDto(long Id);
    private record ItemBandeja(long Id, long PersonaId, int NivelActual);
    private record BandejaResp(List<ItemBandeja> Items, int Total);

    private static readonly DateOnly Efectiva = new(2027, 1, 1);

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hija, long Otra, long Jefe, HttpClient ClienteJefe,
        long Sub, long Ap1, long Ap2, HttpClient ClienteAp1, HttpClient ClienteAp2, long Ajeno, HttpClient ClienteAjeno,
        HttpClient Admin, long PlazaDestino);

    /// <summary>Plaza sembrada (contexto admin) con el calce dado; devuelve su id para enviarla como PlazaIdDestino.</summary>
    private static async Task<long> SembrarPlaza(DatosTenant d, long inst, string numero, long? unidad, string clase, string jornada,
        EstadoPlaza estado = EstadoPlaza.Activa)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = clase, Jornada = jornada, UnidadId = unidad,
            Condicion = Condicion.Propiedad, Estado = estado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "apa-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long personaId, long? unidad, DateOnly desde, DateOnly? hasta,
        Condicion condicion = Condicion.Propiedad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = personaId, Puesto = "Profesional", Clase = "P1", UnidadId = unidad,
            Jornada = "Tiempo completo", Condicion = condicion, VigenciaDesde = desde, VigenciaHasta = hasta,
            FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var jefe = await Persona(d, inst, "jefe", raiz);
        await Nombrar(d, inst, jefe, raiz, new DateOnly(2020, 1, 1), null); // el alcance del proponente sale de su nombramiento vigente
        var sub = await Persona(d, inst, "sub", hija);
        await Nombrar(d, inst, sub, hija, new DateOnly(2020, 1, 1), null);
        var ap1 = await Persona(d, inst, "ap1", otra);
        var ap2 = await Persona(d, inst, "ap2", otra);
        var ajeno = await Persona(d, inst, "ajeno", otra);
        var cJefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", jefe), inst);
        var cAp1 = d.Cliente(await d.UsuarioPoblacion(inst, "ap1@" + codigo + ".test", ap1), inst);
        var cAp2 = d.Cliente(await d.UsuarioPoblacion(inst, "ap2@" + codigo + ".test", ap2), inst);
        var cAjeno = d.Cliente(await d.UsuarioPoblacion(inst, "ajeno@" + codigo + ".test", ajeno), inst);
        var admin = d.Cliente(await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);
        // El destino del traslado por defecto (unidad Otra, clase P2, jornada Medio tiempo): plaza que calza para ocuparla.
        var plazaDestino = await SembrarPlaza(d, inst, "P-DEST", otra, "P2", "Medio tiempo");
        return new Mundo(d, inst, raiz, hija, otra, jefe, cJefe, sub, ap1, ap2, cAp1, cAp2, ajeno, cAjeno, admin, plazaDestino);
    }

    /// <summary>Crea una cadena de aprobacion con los pasos dados y un tipo de accion de Traslado que la usa; devuelve el tipo.</summary>
    private static Task<long> TipoConCadena(Mundo m, params (int Orden, long Persona)[] pasos) => TipoConCadenaClase(m, "Traslado", pasos);

    private static async Task<long> TipoConCadenaClase(Mundo m, string clase, params (int Orden, long Persona)[] pasos)
    {
        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ar = await m.Admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena " + sufijo });
        Assert.Equal(HttpStatusCode.Created, ar.StatusCode);
        var aprob = (await ar.Content.ReadFromJsonAsync<IdDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await m.Admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos",
            pasos.Select(p => new PasoAlta(p.Orden, p.Persona)).ToArray())).StatusCode);
        var tr = await m.Admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Traslado " + sufijo, codigo = "TRA-" + sufijo, clase, tipoAprobacionId = aprob });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        return (await tr.Content.ReadFromJsonAsync<IdDto>())!.Id;
    }

    private static AccionAlta Traslado(long tipo, long persona, long destino, long? plaza) =>
        new(persona, tipo, "Analista", "P2", destino, "Medio tiempo", "Interino", Efectiva, "AP-2027-001", null, plaza);

    private static async Task<SolDto> Proponer(HttpClient c, long tipo, long persona, long destino, long plaza)
    {
        var r = await c.PostAsJsonAsync("/acciones-personal", Traslado(tipo, persona, destino, plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<SolDto>())!;
    }

    private static async Task<List<long>> IdsBandeja(HttpClient c) =>
        (await c.GetFromJsonAsync<BandejaResp>("/acciones-personal/bandeja"))!.Items.Select(i => i.Id).ToList();

    private static async Task<DetalleDto> Detalle(HttpClient c, long id) =>
        (await c.GetFromJsonAsync<DetalleDto>($"/acciones-personal/{id}"))!;

    // (a) + (c): la bandeja muestra al aprobador del nivel actual y la cadena avanza secuencialmente nivel 1 -> nivel 2.
    [Fact]
    public async Task Bandeja_por_nivel_actual_y_cadena_avanza_secuencialmente()
    {
        var m = await Preparar("apa-band");
        var tipo = await TipoConCadena(m, (1, m.Ap1), (2, m.Ap2));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        Assert.Contains(s.Id, await IdsBandeja(m.ClienteAp1));   // aprobador del nivel actual (1)
        Assert.DoesNotContain(s.Id, await IdsBandeja(m.ClienteAp2)); // nivel 2, aun no
        Assert.DoesNotContain(s.Id, await IdsBandeja(m.ClienteJefe)); // proponente, no aprobador
        Assert.Contains(s.Id, await IdsBandeja(m.Admin));        // admin ve todas las EnAprobacion

        Assert.Equal(HttpStatusCode.OK, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);

        var det = await Detalle(m.Admin, s.Id);
        Assert.Equal("EnAprobacion", det.Solicitud.Estado);
        Assert.Equal(2, det.Solicitud.NivelActual);
        Assert.Equal("Aprobado", det.Cadena.Single(p => p.Orden == 1).Estado);
        Assert.Equal("Pendiente", det.Cadena.Single(p => p.Orden == 2).Estado);

        Assert.DoesNotContain(s.Id, await IdsBandeja(m.ClienteAp1)); // ya no es el nivel actual
        Assert.Contains(s.Id, await IdsBandeja(m.ClienteAp2));       // ahora si
    }

    // (b): aprobar por quien no es del nivel actual (salto de nivel) o por un ajeno fuera de la cadena.
    [Fact]
    public async Task Aprobar_fuera_del_nivel_actual_o_fuera_de_la_cadena_no_procede()
    {
        var m = await Preparar("apa-niv");
        var tipo = await TipoConCadena(m, (1, m.Ap1), (2, m.Ap2));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        // aprobador del nivel 2 intentando saltar: en la cadena pero no en el nivel actual -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await m.ClienteAp2.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        // ajeno fuera de la cadena: no debe saber que existe -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await m.ClienteAjeno.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);

        Assert.Equal("EnAprobacion", (await Detalle(m.Admin, s.Id)).Solicitud.Estado);
        Assert.Equal(1, (await Detalle(m.Admin, s.Id)).Solicitud.NivelActual);
    }

    // (b): separacion de deberes: el proponente, aunque sea aprobador del nivel actual, no aprueba su propia solicitud.
    [Fact]
    public async Task Separacion_de_deberes_el_proponente_no_aprueba_la_suya_409()
    {
        var m = await Preparar("apa-sod");
        var tipo = await TipoConCadena(m, (1, m.Jefe)); // el proponente es tambien aprobador del nivel 1
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        Assert.Equal(HttpStatusCode.Conflict, (await m.ClienteJefe.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        Assert.Equal("EnAprobacion", (await Detalle(m.Admin, s.Id)).Solicitud.Estado);
    }

    // (d): aprobar el ultimo nivel auto-aplica: cierra el vigente a FechaEfectiva, crea el nombramiento destino con el
    // numero de accion, enlaza NombramientoResultanteId, Estado=Aprobada y NO cambia el Estado de la persona.
    [Fact]
    public async Task Aprobar_el_ultimo_nivel_auto_aplica_el_nombramiento()
    {
        var m = await Preparar("apa-apl");
        var tipo = await TipoConCadena(m, (1, m.Ap1), (2, m.Ap2));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        Assert.Equal(HttpStatusCode.OK, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.ClienteAp2.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);

        var det = await Detalle(m.Admin, s.Id);
        Assert.Equal("Aprobada", det.Solicitud.Estado);
        Assert.NotNull(det.Solicitud.NombramientoResultanteId);
        Assert.All(det.Cadena, p => Assert.Equal("Aprobado", p.Estado));

        await using var db = m.D.Admin();
        var noms = await db.Nombramientos.Where(n => n.PersonaId == m.Sub).OrderBy(n => n.VigenciaDesde).ToListAsync();
        Assert.Equal(2, noms.Count);
        var cerrado = noms[0];
        var nuevo = noms[1];
        Assert.Equal(Efectiva, cerrado.VigenciaHasta);               // el vigente quedo cerrado a la fecha efectiva
        Assert.Equal(det.Solicitud.NombramientoResultanteId, nuevo.Id);
        Assert.Equal(Efectiva, nuevo.VigenciaDesde);
        Assert.Null(nuevo.VigenciaHasta);
        Assert.Equal("Analista", nuevo.Puesto);
        Assert.Equal("P2", nuevo.Clase);
        Assert.Equal(m.Otra, nuevo.UnidadId);
        Assert.Equal("Medio tiempo", nuevo.Jornada);
        Assert.Equal(Condicion.Interino, nuevo.Condicion);
        Assert.Equal("AP-2027-001", nuevo.NumeroAccionPersonal);
        Assert.Equal(m.PlazaDestino, nuevo.PlazaId); // el nuevo nombramiento OCUPA la plaza destino
        // el Estado de la persona NO cambia (esto no es un cese)
        Assert.Equal(EstadoPersona.Activo, (await db.Personas.SingleAsync(p => p.Id == m.Sub)).Estado);
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "accion_personal_aplicada" && b.EntidadId == s.Id.ToString()));
    }

    // (e): si el nuevo nombramiento solapa (restriccion de exclusion) la transaccion se revierte: 409, la solicitud
    // queda EnAprobacion y el vigente NO se cierra.
    [Fact]
    public async Task Solape_revierte_y_deja_la_solicitud_en_aprobacion_409()
    {
        var m = await Preparar("apa-sol");
        // La persona tiene un vigente [2020, 2030) y un futuro [2030, null). Al aplicar en 2027 se cerraria el vigente
        // a 2027 y el nuevo [2027, null) chocaria con el futuro [2030, null): solape.
        var choca = await Persona(m.D, m.Inst, "choca", m.Hija);
        await Nombrar(m.D, m.Inst, choca, m.Hija, new DateOnly(2020, 1, 1), new DateOnly(2030, 1, 1));
        await Nombrar(m.D, m.Inst, choca, m.Otra, new DateOnly(2030, 1, 1), null);
        var tipo = await TipoConCadena(m, (1, m.Ap1));
        var s = await Proponer(m.ClienteJefe, tipo, choca, m.Otra, m.PlazaDestino);

        var r = await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);

        var det = await Detalle(m.Admin, s.Id);
        Assert.Equal("EnAprobacion", det.Solicitud.Estado);
        Assert.Null(det.Solicitud.NombramientoResultanteId);

        await using var db = m.D.Admin();
        var noms = await db.Nombramientos.Where(n => n.PersonaId == choca).OrderBy(n => n.VigenciaDesde).ToListAsync();
        Assert.Equal(2, noms.Count); // no se creo ninguno
        Assert.Equal(new DateOnly(2030, 1, 1), noms[0].VigenciaHasta); // el vigente NO se cerro a la fecha efectiva
    }

    // Prorroga de un plazo fijo: la propuesta lleva VigenciaHastaDestino y, al aprobarse, el nuevo nombramiento la hereda.
    [Fact]
    public async Task Prorroga_con_vigencia_hasta_destino_la_hereda_el_nuevo_nombramiento()
    {
        var m = await Preparar("apa-pro");
        var pf = await Persona(m.D, m.Inst, "pf", m.Hija);
        await Nombrar(m.D, m.Inst, pf, m.Hija, new DateOnly(2020, 1, 1), null, Condicion.PlazoFijo);
        var tipo = await TipoConCadenaClase(m, "Prorroga", (1, m.Ap1));
        var hasta = new DateOnly(2028, 1, 1);
        // La prorroga conserva el destino (unidad Hija, clase P1, jornada Tiempo completo): plaza que calza para ocuparla.
        var plazaPro = await SembrarPlaza(m.D, m.Inst, "P-PRO", m.Hija, "P1", "Tiempo completo");

        var sin = await m.ClienteJefe.PostAsJsonAsync("/acciones-personal",
            new AccionAlta(pf, tipo, "Profesional", "P1", m.Hija, "Tiempo completo", "PlazoFijo", Efectiva, null, null, plazaPro));
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode); // la pr\u00f3rroga exige el fin de vigencia

        var r = await m.ClienteJefe.PostAsJsonAsync("/acciones-personal",
            new AccionAlta(pf, tipo, "Profesional", "P1", m.Hija, "Tiempo completo", "PlazoFijo", Efectiva, null, hasta, plazaPro));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SolDto>())!;

        Assert.Equal(HttpStatusCode.OK, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        var det = await Detalle(m.Admin, s.Id);
        await using var db = m.D.Admin();
        var nuevo = await db.Nombramientos.SingleAsync(n => n.Id == det.Solicitud.NombramientoResultanteId);
        Assert.Equal(hasta, nuevo.VigenciaHasta);
    }

    // (e'): si no hay vigente a la fecha efectiva, no se aplica: 409 y la solicitud queda EnAprobacion.
    [Fact]
    public async Task Sin_vigente_a_la_fecha_efectiva_no_aplica_409()
    {
        var m = await Preparar("apa-sinvig");
        // Sembramos directamente una solicitud EnAprobacion de una sola etapa cuyo destino no tiene vigente en 2027.
        var huerfana = await Persona(m.D, m.Inst, "huerfana", m.Hija);
        await Nombrar(m.D, m.Inst, huerfana, m.Hija, new DateOnly(2020, 1, 1), new DateOnly(2026, 1, 1)); // cerrado antes de 2027
        var tipo = await TipoConCadena(m, (1, m.Ap1)); // solo para tener un TipoAccionPersonalId valido (la cadena se siembra a mano)
        long solId;
        await using (var db = m.D.Admin())
        {
            var sol = new SolicitudAccionPersonal
            {
                InstitucionId = m.Inst, PersonaId = huerfana, TipoAccionPersonalId = tipo, Puesto = "Analista", Clase = "P2",
                UnidadId = m.Otra, Jornada = "Medio tiempo", Condicion = Condicion.Interino, FechaEfectiva = Efectiva,
                NumeroAccionPersonal = "AP-X", Estado = EstadoSolicitudAccion.EnAprobacion, NivelActual = 1,
                SolicitadoPor = 999, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.SolicitudesAccionPersonal.Add(sol);
            await db.SaveChangesAsync();
            db.AprobacionesAccion.Add(new AprobacionAccion
            {
                InstitucionId = m.Inst, SolicitudId = sol.Id, Orden = 1, AprobadorPersonaId = m.Ap1,
                Estado = EstadoPasoAprobacion.Pendiente,
            });
            await db.SaveChangesAsync();
            solId = sol.Id;
        }

        Assert.Equal(HttpStatusCode.Conflict, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{solId}/aprobar")).StatusCode);
        var det = await Detalle(m.Admin, solId);
        Assert.Equal("EnAprobacion", det.Solicitud.Estado);
        Assert.Null(det.Solicitud.NombramientoResultanteId);
    }

    // (f): rechazar en cualquier nivel detiene la cadena y guarda el motivo; luego no se vuelve a resolver.
    [Fact]
    public async Task Rechazar_detiene_la_cadena_y_guarda_el_motivo()
    {
        var m = await Preparar("apa-rech");
        var tipo = await TipoConCadena(m, (1, m.Ap1), (2, m.Ap2));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        var r = await m.ClienteAp1.PostAsJsonAsync($"/acciones-personal/{s.Id}/rechazar", new { motivo = "No procede el traslado" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var det = await Detalle(m.Admin, s.Id);
        Assert.Equal("Rechazada", det.Solicitud.Estado);
        Assert.Equal("Rechazado", det.Cadena.Single(p => p.Orden == 1).Estado);

        await using var db = m.D.Admin();
        var sol = await db.SolicitudesAccionPersonal.SingleAsync(x => x.Id == s.Id);
        Assert.Equal("No procede el traslado", sol.MotivoRechazo);
        Assert.NotNull(sol.FechaResolucion);
        Assert.Equal(0, await db.Nombramientos.CountAsync(n => n.PersonaId == m.Sub && n.VigenciaDesde == Efectiva));

        // un aprobador de otro nivel ya no la puede tocar (no es el nivel actual) -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await m.ClienteAp2.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        // una resuelta no se vuelve a resolver (el admin pasa el filtro de cadena, pero el estado ya no lo permite) -> 409
        Assert.Equal(HttpStatusCode.Conflict, (await m.Admin.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
    }

    // (f'): el motivo de rechazo es obligatorio.
    [Fact]
    public async Task Rechazar_sin_motivo_da_400()
    {
        var m = await Preparar("apa-rechmot");
        var tipo = await TipoConCadena(m, (1, m.Ap1));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.ClienteAp1.PostAsJsonAsync($"/acciones-personal/{s.Id}/rechazar", new { motivo = "  " })).StatusCode);
        Assert.Equal("EnAprobacion", (await Detalle(m.Admin, s.Id)).Solicitud.Estado);
    }

    // (f''): seguridad anti-oraculo: un actor de la MISMA institucion que no es admin ni esta en la cadena recibe 404
    // AUN con motivo vacio. La visibilidad/elegibilidad (404) va ANTES de la validacion del motivo (400); de lo contrario
    // 400 para un id existente vs 404 para uno inexistente revelaria la existencia de la accion.
    [Fact]
    public async Task Rechazar_actor_no_elegible_con_motivo_vacio_da_404_no_400()
    {
        var m = await Preparar("apa-rechora");
        var tipo = await TipoConCadena(m, (1, m.Ap1));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        // ajeno (misma institucion, fuera de la cadena, no admin) con motivo vacio: 404 (no 400).
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.ClienteAjeno.PostAsJsonAsync($"/acciones-personal/{s.Id}/rechazar", new { motivo = "  " })).StatusCode);
        // id inexistente con el mismo actor: tambien 404, indistinguible del caso anterior.
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.ClienteAjeno.PostAsJsonAsync("/acciones-personal/999999/rechazar", new { motivo = "  " })).StatusCode);
        Assert.Equal("EnAprobacion", (await Detalle(m.Admin, s.Id)).Solicitud.Estado);
    }

    // (g): aislamiento entre instituciones: un aprobador de A no ve ni resuelve solicitudes de B.
    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var a = await Preparar("apa-iso-a");
        var b = await Preparar("apa-iso-b");
        var tipoB = await TipoConCadena(b, (1, b.Ap1));
        var s = await Proponer(b.ClienteJefe, tipoB, b.Sub, b.Otra, b.PlazaDestino);

        Assert.DoesNotContain(s.Id, await IdsBandeja(a.ClienteAp1));
        Assert.DoesNotContain(s.Id, await IdsBandeja(a.Admin));
        Assert.Equal(HttpStatusCode.NotFound, (await a.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.ClienteAp1.PostAsJsonAsync($"/acciones-personal/{s.Id}/rechazar", new { motivo = "x" })).StatusCode);

        await using var db = a.D.Admin();
        Assert.Equal(EstadoSolicitudAccion.EnAprobacion, (await db.SolicitudesAccionPersonal.SingleAsync(x => x.Id == s.Id)).Estado);
    }

    // Inc 22: step-up en el aprobar de acciones (sin cabeceras 400 y sin cambio; con clave correcta aprueba).
    [Fact]
    public async Task StepUp_aprobar_sin_cabeceras_400_y_con_clave_correcta_aprueba()
    {
        var m = await Preparar("apa-su");
        var tipo = await TipoConCadena(m, (1, m.Ap1));
        var s = await Proponer(m.ClienteJefe, tipo, m.Sub, m.Otra, m.PlazaDestino);

        Assert.Equal(HttpStatusCode.BadRequest, (await m.ClienteAp1.PostAsync($"/acciones-personal/{s.Id}/aprobar", null)).StatusCode);
        Assert.Equal("EnAprobacion", (await Detalle(m.Admin, s.Id)).Solicitud.Estado);

        Assert.Equal(HttpStatusCode.OK, (await m.ClienteAp1.PostAprobarAsync($"/acciones-personal/{s.Id}/aprobar")).StatusCode);
        Assert.Equal("Aprobada", (await Detalle(m.Admin, s.Id)).Solicitud.Estado);
    }
}
