using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.AccionesPersonal;
using Gente360.Infraestructura.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Cierre de la firma de una accion de personal (Inc 14, 7.2 + 12.1): el callback (via <see cref="CierreResolucionAccion"/>)
/// liga la resolucion firmada y aplica el nombramiento. Exito -> Aprobada; conflicto -> FirmadaPendienteAplicar (sin perder la
/// firma, nunca 500) y RH re-aplica por <c>POST /acciones-personal/{id}/aplicar</c>; firma no completada -> Rechazada.
/// </summary>
public class AccionCierreTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AltaAccion(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);
    private record SolDto(long Id, long PersonaId, string Estado, int NivelActual, long SolicitadoPor);
    private record ProponerFirmaResp(SolDto Solicitud, string UrlFirma, string Codigo, string Referencia, long SolicitudFirmaId);
    private record IdDto(long Id);
    private record PasoAlta(int Orden, long AprobadorPersonaId);

    private static readonly DateOnly Efectiva = new(2027, 1, 1);

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "N", PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long personaId, long? unidad, long? plaza = null)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = personaId, Puesto = "Profesional", Clase = "P1", UnidadId = unidad,
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1),
            VigenciaHasta = null, PlazaId = plaza, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<long> SembrarPlaza(DatosTenant d, long inst, string numero, long? unidad, string clase, string jornada)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = clase, Jornada = jornada, UnidadId = unidad,
            Condicion = Condicion.Propiedad, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hija, long Otra, long Funcionario, long UsuarioFuncionario,
        long PlazaDestino, HttpClient Admin, FabricaFirmaOficial Fab);

    private async Task<Mundo> Preparar(FabricaFirmaOficial fab, string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var funcionario = await Persona(d, inst, codigo + "-func", hija);
        var uFunc = await d.UsuarioPoblacion(inst, "func@" + codigo + ".test", funcionario);
        await Nombrar(d, inst, funcionario, hija);
        var plaza = await SembrarPlaza(d, inst, codigo + "-PD", otra, "P2", "Medio tiempo");
        var admin = ClienteFab(fab, await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);
        return new Mundo(d, inst, raiz, hija, otra, funcionario, uFunc, plaza, admin, fab);
    }

    private static HttpClient ClienteFab(FabricaFirmaOficial fab, long usuario, long inst)
    {
        var c = fab.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    private static async Task<long> TipoConCadena(HttpClient admin, string clase, params (int Orden, long Persona)[] pasos)
    {
        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ar = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-aprobacion", new { nombre = "Cadena " + sufijo });
        Assert.Equal(HttpStatusCode.Created, ar.StatusCode);
        var aprob = (await ar.Content.ReadFromJsonAsync<IdDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/acciones-personal/config/tipos-aprobacion/{aprob}/pasos",
            pasos.Select(p => new PasoAlta(p.Orden, p.Persona)).ToArray())).StatusCode);
        var tr = await admin.PostAsJsonAsync("/acciones-personal/config/tipos-accion",
            new { nombre = "Traslado " + sufijo, codigo = "TRA-" + sufijo, clase, tipoAprobacionId = aprob });
        Assert.Equal(HttpStatusCode.Created, tr.StatusCode);
        return (await tr.Content.ReadFromJsonAsync<IdDto>())!.Id;
    }

    private static AltaAccion Traslado(long tipo, long persona, long destino, long plaza) =>
        new(persona, tipo, "Analista", "P2", destino, "Medio tiempo", "Interino", Efectiva, "AP-2027-001", null, plaza);

    /// <summary>Crea una accion EnFirma (via proponer con RUBRICA) y devuelve su id. El proponente es un jefe NO firmante (SoD).</summary>
    private async Task<long> ProponerEnFirma(Mundo m, string codigo)
    {
        var jefe = await Persona(m.D, m.Inst, codigo + "-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var ap1 = await Persona(m.D, m.Inst, codigo + "-ced1", m.Otra);
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, ap1));
        var jefeCli = ClienteFab(m.Fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@" + codigo + ".test", jefe), m.Inst);
        var r = await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ProponerFirmaResp>())!.Solicitud.Id;
    }

    private static SolicitudFirma FirmaDe(long inst, long solId, long persona) => new()
    {
        InstitucionId = inst, PersonaId = persona, Tipo = TipoFirma.ResolucionAccion,
        EntidadTipo = "accion_personal", EntidadId = solId,
    };

    private async Task<SolicitudAccionPersonal> AccionDe(DatosTenant d, long solId)
    {
        await using var db = d.Admin();
        return await db.SolicitudesAccionPersonal.AsNoTracking().SingleAsync(x => x.Id == solId);
    }

    private async Task GenerarEventos(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
        await gen.GenerarEventosAsync(inst, new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
    }

    // (1) Cierre Completada: liga el Documento, aplica el nombramiento -> Aprobada (+ NombramientoResultanteId) y notifica.
    [Fact]
    public async Task Cierre_completada_aplica_nombramiento_queda_aprobada_liga_documento_y_notifica()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        var m = await Preparar(fab, "aci-ok");
        var solId = await ProponerEnFirma(m, "aci-ok");

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst }))
            await new CierreResolucionAccion(new SolicitudAccionPersonalRepositorio(db)).CerrarCompletadaAsync(m.Inst, FirmaDe(m.Inst, solId, m.Funcionario), 4242);

        var sol = await AccionDe(m.D, solId);
        Assert.Equal(EstadoSolicitudAccion.Aprobada, sol.Estado);
        Assert.NotNull(sol.NombramientoResultanteId);
        Assert.Equal(4242, sol.ResolucionDocumentoId);        // resolucion firmada ligada a la accion
        Assert.Null(sol.ResueltoPor);                         // actor = sistema
        Assert.NotNull(sol.FechaResolucion);

        // Nuevo nombramiento del funcionario en la plaza destino.
        await using (var db = m.D.Admin())
            Assert.True(await db.Nombramientos.AnyAsync(n => n.Id == sol.NombramientoResultanteId && n.PersonaId == m.Funcionario));

        // Notifica accion_personal_resuelta (via bitacora accion_personal_aplicada -> generador de eventos).
        await GenerarEventos(m.Inst);
        await using (var db = m.D.Admin())
            Assert.Contains(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync(),
                n => n.Tipo == "accion_personal_resuelta" && n.UsuarioId == m.UsuarioFuncionario);
    }

    // (2) Conflicto al aplicar (plaza ocupada): FirmadaPendienteAplicar + firma conservada, nunca 500, avisa a RH;
    //     POST /aplicar re-aplica -> Aprobada; si re-choca sigue FirmadaPendienteAplicar.
    [Fact]
    public async Task Conflicto_al_aplicar_queda_pendiente_conserva_firma_avisa_rh_y_reaplicar_resuelve()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        var m = await Preparar(fab, "aci-conf");
        // RH con el permiso real (sin bypass): recibe el aviso de pendiente de aplicar.
        var uRh = await m.D.Usuario(m.Inst, "rh@aci-conf.test", false, ("personas", "ver.todas"));
        // Ocupa la plaza destino con un nombramiento vigente de OTRA persona (fuerza PlazaOcupadaAlAplicar).
        var ocupante = await Persona(m.D, m.Inst, "aci-conf-ocu", m.Otra);
        await Nombrar(m.D, m.Inst, ocupante, m.Otra, plaza: m.PlazaDestino);
        var solId = await ProponerEnFirma(m, "aci-conf");

        // Cierre: nunca lanza; deja la accion pendiente de aplicar con la firma conservada.
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst }))
            await new CierreResolucionAccion(new SolicitudAccionPersonalRepositorio(db)).CerrarCompletadaAsync(m.Inst, FirmaDe(m.Inst, solId, m.Funcionario), 5252);

        var pend = await AccionDe(m.D, solId);
        Assert.Equal(EstadoSolicitudAccion.FirmadaPendienteAplicar, pend.Estado);
        Assert.Equal(5252, pend.ResolucionDocumentoId);       // la resolucion firmada NO se pierde
        Assert.Null(pend.NombramientoResultanteId);
        Assert.NotNull(pend.MotivoRechazo);                   // conflicto registrado

        // Avisa a RH (accion_personal_pendiente_aplicar).
        await GenerarEventos(m.Inst);
        await using (var db = m.D.Admin())
            Assert.Contains(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync(),
                n => n.Tipo == "accion_personal_pendiente_aplicar" && n.UsuarioId == uRh);

        // RH re-aplica SIN resolver el conflicto: vuelve a chocar (409) y sigue FirmadaPendienteAplicar.
        var reNo = await m.Admin.PostAsync($"/acciones-personal/{solId}/aplicar", null);
        Assert.Equal(HttpStatusCode.Conflict, reNo.StatusCode);
        Assert.Equal(EstadoSolicitudAccion.FirmadaPendienteAplicar, (await AccionDe(m.D, solId)).Estado);

        // Libera la plaza (cierra el nombramiento ocupante antes de la fecha efectiva) y re-aplica -> Aprobada.
        await using (var db = m.D.Admin())
        {
            var ocu = await db.Nombramientos.SingleAsync(n => n.PersonaId == ocupante && n.PlazaId == m.PlazaDestino);
            ocu.VigenciaHasta = new DateOnly(2026, 12, 31);
            await db.SaveChangesAsync();
        }
        var reOk = await m.Admin.PostAsync($"/acciones-personal/{solId}/aplicar", null);
        Assert.Equal(HttpStatusCode.OK, reOk.StatusCode);
        var resuelta = await AccionDe(m.D, solId);
        Assert.Equal(EstadoSolicitudAccion.Aprobada, resuelta.Estado);
        Assert.NotNull(resuelta.NombramientoResultanteId);
        Assert.Equal(5252, resuelta.ResolucionDocumentoId);   // el documento sigue ligado
    }

    // (3) Firma no completada: Rechazada con motivo "firma no completada", notifica firma_no_completada, re-proponer permitido.
    [Fact]
    public async Task Cierre_no_completada_deja_rechazada_notifica_y_permite_reproponer()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        var m = await Preparar(fab, "aci-nc");
        var solId = await ProponerEnFirma(m, "aci-nc");

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst }))
            await new CierreResolucionAccion(new SolicitudAccionPersonalRepositorio(db)).CerrarNoCompletadaAsync(m.Inst, FirmaDe(m.Inst, solId, m.Funcionario));

        var sol = await AccionDe(m.D, solId);
        Assert.Equal(EstadoSolicitudAccion.Rechazada, sol.Estado);
        Assert.NotNull(sol.MotivoRechazo);
        await using (var db = m.D.Admin())
            Assert.Contains(await db.Bitacora.AsNoTracking()
                    .Where(x => x.InstitucionId == m.Inst && x.EntidadId == solId.ToString()).Select(x => x.Accion).ToListAsync(),
                a => a == "accion_personal_firma_no_completada");

        // Notifica firma_no_completada (al funcionario, via Solicitante/Persona de la entidad).
        await GenerarEventos(m.Inst);
        await using (var db = m.D.Admin())
            Assert.Contains(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync(),
                n => n.Tipo == "firma_no_completada" && n.UsuarioId == m.UsuarioFuncionario);

        // Re-proponer permitido: una accion Rechazada no bloquea una nueva propuesta sobre el mismo funcionario.
        var solId2 = await ProponerEnFirma(m, "aci-nc2");
        Assert.NotEqual(solId, solId2);
        Assert.Equal(EstadoSolicitudAccion.EnFirma, (await AccionDe(m.D, solId2)).Estado);
    }
}
