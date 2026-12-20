using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Cliente RUBRICA falso para acciones: registra la ultima creacion y cancelacion, simula un fallo HTTP y responde un
/// estado de paquete configurable para el avance (ObtenerEstadoAsync).
/// </summary>
public sealed class ClienteRubricaFalsoAccion : IClienteRubrica
{
    public int? ErrorEstado;
    public byte[]? UltimoPdf;
    public DatosPaquete? UltimosDatos;
    public string? CodigoCancelado;
    public PaqueteCreado Respuesta = new("PKG-ACC", "https://firma.test/firmar/PKG-ACC");
    public EstadoPaqueteRubrica Estado = new("EnProceso",
        [new DocEstado(1, "Firmada", "abc", "resolucion.pdf", null)]);

    public Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct)
    {
        UltimoPdf = pdf;
        UltimosDatos = datos;
        if (ErrorEstado is int e) throw new Gente360.Infraestructura.Firma.ErrorRubricaException(e, "cedulas desconocidas");
        return Task.FromResult(Respuesta);
    }

    public Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct) => Task.FromResult(Estado);
    public Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct) => throw new NotSupportedException();
    public Task CancelarAsync(string codigo, CancellationToken ct) { CodigoCancelado = codigo; return Task.CompletedTask; }
}

/// <summary>
/// Flujo de firma por la cadena de una accion de personal (Inc 14, 7.2). Gate Habilitado: apagado = flujo viejo intacto;
/// encendido = proponer crea el paquete RUBRICA con la cadena como firmantes en orden y la accion entra EnFirma.
/// </summary>
public class AccionFirmaFlujoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record AltaAccion(long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, long? UnidadId, string Jornada,
        string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal = null, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);
    private record SolDto(long Id, long PersonaId, string Estado, int NivelActual, long SolicitadoPor);
    private record ProponerFirmaResp(SolDto Solicitud, string UrlFirma, string Codigo, string Referencia, long SolicitudFirmaId);
    private record PasoDto(int Orden, long AprobadorPersonaId, string Estado);
    private record DocFirma(int Orden, string Estado);
    private record AvanceDto(string EstadoPaquete, List<DocFirma> Documentos);
    private record FirmaBloque(string? Codigo, string Estado, string? UrlFirma, AvanceDto? Avance);
    private record DetalleResp(SolDto Solicitud, List<PasoDto> Cadena, FirmaBloque? Firma);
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

    private static async Task Nombrar(DatosTenant d, long inst, long personaId, long? unidad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = personaId, Puesto = "Profesional", Clase = "P1", UnidadId = unidad,
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1),
            VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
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

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hija, long Otra, long Funcionario, long PlazaDestino,
        HttpClient Admin);

    private async Task<Mundo> Preparar(FabricaFirmaOficial fab, string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var funcionario = await Persona(d, inst, codigo + "-func", hija);
        await Nombrar(d, inst, funcionario, hija);
        var plaza = await SembrarPlaza(d, inst, codigo + "-PD", otra, "P2", "Medio tiempo");
        var admin = ClienteFab(fab, await d.Usuario(inst, "adm@" + codigo + ".test", admin: true), inst);
        return new Mundo(d, inst, raiz, hija, otra, funcionario, plaza, admin);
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

    private async Task GenerarEventos(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
        await gen.GenerarEventosAsync(inst, new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
    }

    private static async Task<SolicitudFirma?> FirmaDe(DatosTenant d, long inst, long solId)
    {
        await using var db = d.Admin();
        return await db.SolicitudesFirma.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.EntidadTipo == "accion_personal" && x.EntidadId == solId);
    }

    private static async Task<EstadoSolicitudAccion> EstadoDe(DatosTenant d, long inst, long solId)
    {
        await using var db = d.Admin();
        return (await db.SolicitudesAccionPersonal.AsNoTracking().SingleAsync(x => x.Id == solId)).Estado;
    }

    // (1) Habilitado=false: el flujo viejo de aprobacion por clic sigue igual (EnAprobacion, sin paquete ni SolicitudFirma).
    [Fact]
    public async Task Con_firma_apagada_proponer_queda_en_aprobacion_sin_paquete()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("afa-off");
        var raiz = await VacSiembra.Unidad(d, inst, "R", null);
        var hija = await VacSiembra.Unidad(d, inst, "H", raiz);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var jefe = await Persona(d, inst, "afa-off-jefe", raiz);
        await Nombrar(d, inst, jefe, raiz);
        var func = await Persona(d, inst, "afa-off-func", hija);
        await Nombrar(d, inst, func, hija);
        var ap1 = await Persona(d, inst, "afa-off-ap1", otra);
        var plaza = await SembrarPlaza(d, inst, "afa-off-PD", otra, "P2", "Medio tiempo");
        var admin = d.Cliente(await d.Usuario(inst, "adm@afa-off.test", admin: true), inst);
        var tipo = await TipoConCadena(admin, "Traslado", (1, ap1));
        var jefeCli = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@afa-off.test", jefe), inst);

        var r = await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, func, otra, plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SolDto>())!;
        Assert.Equal("EnAprobacion", s.Estado);
        Assert.Null(await FirmaDe(d, inst, s.Id)); // sin firma apagado: no hay SolicitudFirma
    }

    // (2) Habilitado=true: proponer genera resolucion + paquete con la cadena en orden, queda EnFirma, SolicitudFirma del
    // funcionario con la referencia correcta, y notifica accion_personal_para_firma a los aprobadores de la cadena.
    [Fact]
    public async Task Proponer_en_firma_crea_paquete_en_orden_queda_enfirma_y_notifica()
    {
        var falso = new ClienteRubricaFalsoAccion();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var m = await Preparar(fab, "afa-ok");
        var jefe = await Persona(m.D, m.Inst, "afa-ok-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var ap1 = await Persona(m.D, m.Inst, "afa-ok-ced1", m.Otra);
        var ap2 = await Persona(m.D, m.Inst, "afa-ok-ced2", m.Otra);
        var uAp1 = await m.D.UsuarioPoblacion(m.Inst, "ap1@afa-ok.test", ap1);
        var uAp2 = await m.D.UsuarioPoblacion(m.Inst, "ap2@afa-ok.test", ap2);
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, ap1), (2, ap2));
        var jefeCli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@afa-ok.test", jefe), m.Inst);

        var r = await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var resp = (await r.Content.ReadFromJsonAsync<ProponerFirmaResp>())!;
        Assert.Equal("EnFirma", resp.Solicitud.Estado);
        Assert.Equal("https://firma.test/firmar/PKG-ACC", resp.UrlFirma);
        Assert.Equal($"g360-{m.Inst}-accion-{resp.Solicitud.Id}-1", resp.Referencia);

        // Firmantes = cedulas de la cadena en orden (ap1 paso 1, ap2 paso 2); PDF real.
        Assert.NotNull(falso.UltimosDatos);
        Assert.Equal(new[] { "afa-ok-ced1", "afa-ok-ced2" }, falso.UltimosDatos!.Firmantes.ToArray());
        Assert.Equal(resp.Referencia, falso.UltimosDatos.ReferenciaExterna);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(falso.UltimoPdf!, 0, 4));

        // Accion EnFirma; SolicitudFirma del FUNCIONARIO, Enviada, tipo ResolucionAccion.
        Assert.Equal(EstadoSolicitudAccion.EnFirma, await EstadoDe(m.D, m.Inst, resp.Solicitud.Id));
        var firma = (await FirmaDe(m.D, m.Inst, resp.Solicitud.Id))!;
        Assert.Equal(m.Funcionario, firma.PersonaId);
        Assert.Equal(TipoFirma.ResolucionAccion, firma.Tipo);
        Assert.Equal(EstadoFirma.Enviada, firma.Estado);
        Assert.Equal("PKG-ACC", firma.CodigoRubrica);

        // Notifica a los aprobadores de la cadena (via bitacora -> generador de eventos).
        await GenerarEventos(m.Inst);
        await using var db = m.D.Admin();
        var notis = await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.Tipo == "accion_personal_para_firma").ToListAsync();
        Assert.Contains(notis, n => n.UsuarioId == uAp1);
        Assert.Contains(notis, n => n.UsuarioId == uAp2);
    }

    // (3) SoD: si el proponente esta en la cadena de firmantes, la creacion se rechaza con 409 y no crea nada.
    [Fact]
    public async Task Separacion_de_deberes_proponente_en_la_cadena_409()
    {
        var falso = new ClienteRubricaFalsoAccion();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var m = await Preparar(fab, "afa-sod");
        var jefe = await Persona(m.D, m.Inst, "afa-sod-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, jefe)); // el proponente es firmante
        var jefeCli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@afa-sod.test", jefe), m.Inst);

        var r = await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Null(falso.UltimosDatos);                                // nunca se llamo a RUBRICA
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesFirma.CountAsync(x => x.InstitucionId == m.Inst));
        Assert.Equal(0, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == m.Inst)); // nada persistido
    }

    // (4) Precondicion: un aprobador de la cadena sin cedula -> 422, sin paquete y sin accion persistida.
    [Fact]
    public async Task Aprobador_sin_cedula_devuelve_422_sin_paquete()
    {
        var falso = new ClienteRubricaFalsoAccion();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var m = await Preparar(fab, "afa-ced");
        var jefe = await Persona(m.D, m.Inst, "afa-ced-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var ap1 = await Persona(m.D, m.Inst, "afa-ced-ok", m.Otra);
        var apSin = await Persona(m.D, m.Inst, "", m.Otra);            // sin identificacion
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, ap1), (2, apSin));
        var jefeCli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@afa-ced.test", jefe), m.Inst);

        var r = await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Null(falso.UltimosDatos);                                // no se creo el paquete
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesFirma.CountAsync(x => x.InstitucionId == m.Inst));
        Assert.Equal(0, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == m.Inst));
    }

    // (5) RUBRICA 400 -> falla en firme: la accion NO entra en EnFirma y no queda SolicitudFirma.
    [Fact]
    public async Task Rubrica_400_falla_en_firme_sin_enfirma()
    {
        var falso = new ClienteRubricaFalsoAccion { ErrorEstado = 400 };
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var m = await Preparar(fab, "afa-400");
        var jefe = await Persona(m.D, m.Inst, "afa-400-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var ap1 = await Persona(m.D, m.Inst, "afa-400-ced1", m.Otra);
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, ap1));
        var jefeCli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@afa-400.test", jefe), m.Inst);

        var r = await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.NotNull(falso.UltimosDatos); // se intento crear el paquete y RUBRICA respondio 400
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesFirma.CountAsync(x => x.InstitucionId == m.Inst)); // sin SolicitudFirma colgada
        // La accion quedo Solicitada (no EnFirma): nunca entro en firma.
        var acciones = await db.SolicitudesAccionPersonal.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync();
        Assert.All(acciones, a => Assert.NotEqual(EstadoSolicitudAccion.EnFirma, a.Estado));
    }

    // (6) Con firma activa el aprobar por clic no resuelve (409 + urlFirma); rechazar cancela el paquete y deja Rechazada.
    [Fact]
    public async Task Aprobar_por_clic_no_resuelve_y_rechazar_cancela_el_paquete()
    {
        var falso = new ClienteRubricaFalsoAccion();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var m = await Preparar(fab, "afa-clic");
        var jefe = await Persona(m.D, m.Inst, "afa-clic-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var ap1 = await Persona(m.D, m.Inst, "afa-clic-ced1", m.Otra);
        var ap1Cli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "ap1@afa-clic.test", ap1), m.Inst);
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, ap1));
        var jefeCli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@afa-clic.test", jefe), m.Inst);

        var resp = (await (await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino)))
            .Content.ReadFromJsonAsync<ProponerFirmaResp>())!;

        // Aprobar por clic: 409 (se firma en RUBRICA), SIN cabeceras de step-up (la rama EnFirma esta exenta) y la accion sigue EnFirma.
        var ap = await ap1Cli.PostAsync($"/acciones-personal/{resp.Solicitud.Id}/aprobar", null);
        Assert.Equal(HttpStatusCode.Conflict, ap.StatusCode);
        Assert.Equal(EstadoSolicitudAccion.EnFirma, await EstadoDe(m.D, m.Inst, resp.Solicitud.Id));

        // Rechazar: cancela el paquete RUBRICA y deja la accion Rechazada con motivo; la SolicitudFirma queda Cancelada.
        var re = await ap1Cli.PostAsJsonAsync($"/acciones-personal/{resp.Solicitud.Id}/rechazar", new { motivo = "No procede" });
        Assert.Equal(HttpStatusCode.OK, re.StatusCode);
        Assert.Equal("PKG-ACC", falso.CodigoCancelado);
        Assert.Equal(EstadoSolicitudAccion.Rechazada, await EstadoDe(m.D, m.Inst, resp.Solicitud.Id));
        var firma = (await FirmaDe(m.D, m.Inst, resp.Solicitud.Id))!;
        Assert.Equal(EstadoFirma.Cancelada, firma.Estado);
        await using var db = m.D.Admin();
        Assert.Equal("No procede", (await db.SolicitudesAccionPersonal.SingleAsync(x => x.Id == resp.Solicitud.Id)).MotivoRechazo);
    }

    // (7) El detalle expone la urlFirma y el avance del paquete (bajo demanda, via ObtenerEstadoAsync).
    [Fact]
    public async Task Detalle_expone_urlfirma_y_avance()
    {
        var falso = new ClienteRubricaFalsoAccion();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var m = await Preparar(fab, "afa-det");
        var jefe = await Persona(m.D, m.Inst, "afa-det-jefe", m.Raiz);
        await Nombrar(m.D, m.Inst, jefe, m.Raiz);
        var ap1 = await Persona(m.D, m.Inst, "afa-det-ced1", m.Otra);
        var ap1Cli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "ap1@afa-det.test", ap1), m.Inst);
        var tipo = await TipoConCadena(m.Admin, "Traslado", (1, ap1));
        var jefeCli = ClienteFab(fab, await m.D.UsuarioPoblacion(m.Inst, "jefe@afa-det.test", jefe), m.Inst);

        var resp = (await (await jefeCli.PostAsJsonAsync("/acciones-personal", Traslado(tipo, m.Funcionario, m.Otra, m.PlazaDestino)))
            .Content.ReadFromJsonAsync<ProponerFirmaResp>())!;

        var det = (await ap1Cli.GetFromJsonAsync<DetalleResp>($"/acciones-personal/{resp.Solicitud.Id}"))!;
        Assert.Equal("EnFirma", det.Solicitud.Estado);
        Assert.NotNull(det.Firma);
        Assert.Equal("PKG-ACC", det.Firma!.Codigo);
        Assert.Contains("PKG-ACC", det.Firma.UrlFirma);           // urlFirma expuesta
        Assert.NotNull(det.Firma.Avance);
        Assert.Equal("EnProceso", det.Firma.Avance!.EstadoPaquete); // avance via ObtenerEstadoAsync (cliente falso)
    }
}
