using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Firma;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Pruebas.Planillas;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 38 (§7.4, Review Focus 4): con RUBRICA cada accion de escala es un documento (la resolucion salarial con montos) que se
/// firma alla; el cierre del callback (sin usuario) aplica en los dos esquemas o deja la accion pendiente de aplicar, y el PDF
/// firmado se archiva como confidencial: solo lo ven quien tiene planilla.ver o los firmantes de la accion.
/// </summary>
public class AccionesEscalaFirmaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    /// <summary>Cuenta los paquetes creados y delega en el falso de AccionFirmaFlujoTests.</summary>
    private sealed class Contador(ClienteRubricaFalsoAccion falso) : IClienteRubrica
    {
        public int Paquetes;
        public readonly List<DatosPaquete> Datos = [];

        public async Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct)
        {
            Interlocked.Increment(ref Paquetes);
            Datos.Add(datos);
            Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
            return await falso.CrearPaqueteAsync(pdf, nombreArchivo, datos, ct);
        }

        public Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct) => falso.ObtenerEstadoAsync(codigo, ct);
        public Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct) => falso.DescargarDocumentoAsync(codigo, orden, ct);
        public Task CancelarAsync(string codigo, CancellationToken ct) => falso.CancelarAsync(codigo, ct);
    }

    private const string MotivoMismaPersona =
        "Quien envi\u00f3 la acci\u00f3n y quien la firm\u00f3 deben ser personas distintas, y ninguno puede ser la persona destinataria.";

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado)
    {
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {texto}");
        return JsonDocument.Parse(texto).RootElement.Clone();
    }

    private static HttpClient Cliente(WebApplicationFactory<Program> fab, long usuario, long inst)
    {
        var c = fab.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    /// <summary>Escalar con el rol administrador (sin RLS); null si no hay fila o es NULL.</summary>
    private async Task<object?> Valor(string sql, params (string, object)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        var r = await cmd.ExecuteScalarAsync();
        return r is DBNull ? null : r;
    }

    private async Task<string?> Estado(long accion) =>
        (string?)await Valor("SELECT estado FROM solicitud_accion_personal WHERE id = @id", ("id", accion));

    private static async Task<Dictionary<long, long>> Generar(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m)
    {
        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, m.EscalaCreadaPor, CancellationToken.None));
        Assert.Equal(4, r.Generadas);
        await using var db = m.D.Admin();
        return await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == m.Inst && x.EscalaNumero == 2).ToDictionaryAsync(x => x.PersonaId, x => x.Id);
    }

    private static async Task<JsonElement> Enviar(WebApplicationFactory<Program> fab, SemillaAumentoEscala.Mundo m, IEnumerable<long> ids) =>
        await Json(await Cliente(fab, m.Calc, m.Inst).PostAsJsonAsync("/acciones-personal/enviar", new { ids = ids.ToArray() }), HttpStatusCode.OK);

    /// <summary>
    /// Lo que hace el callback de RUBRICA al completarse el paquete, en un alcance sin HttpContext con la institucion fijada:
    /// archiva el PDF firmado, marca la SolicitudFirma y despacha al ICierreFirma de su tipo. Devuelve el id del Documento.
    /// </summary>
    private static Task<long> CerrarComoCallback(SemillaAumentoEscala s, WebApplicationFactory<Program> fab, SemillaAumentoEscala.Mundo m, long accion, long personaId) =>
        s.EnAlcance<IServiceProvider, long>(m.Inst, async sp =>
        {
            var firmas = sp.GetRequiredService<ISolicitudFirmaRepositorio>();
            var db = sp.GetRequiredService<Gente360.Infraestructura.Persistencia.Gente360DbContext>();
            var sf = await db.SolicitudesFirma.AsNoTracking().SingleAsync(x => x.InstitucionId == m.Inst && x.EntidadTipo == "accion_personal" && x.EntidadId == accion);
            Assert.Equal(TipoFirma.ResolucionAccionSalarial, sf.Tipo);
            var pdf = "%PDF-1.4 resolucion salarial firmada"u8.ToArray();
            var docId = await sp.GetRequiredService<IAlmacenDocumentoFirmado>().GuardarAsync(m.Inst, sf.Tipo, personaId,
                $"resolucion-accion-{accion}.pdf", pdf, Convert.ToHexStringLower(SHA256.HashData(pdf)));
            Assert.True(await firmas.MarcarFirmadaAsync(m.Inst, sf.Id, docId, Guid.NewGuid()));
            var cierre = sp.GetRequiredService<IEnumerable<ICierreFirma>>().Single(c => c.Tipo == TipoFirma.ResolucionAccionSalarial);
            await cierre.CerrarCompletadaAsync(m.Inst, sf, docId);
            return docId;
        }, fab);

    /// <summary>Agrega al usuario un rol con los permisos dados (sin tocar sus otros roles).</summary>
    private static async Task Permisos(SemillaAumentoEscala.Mundo m, long usuario, params (string Recurso, string Accion)[] permisos)
    {
        await using var db = m.D.Admin();
        var rol = new Rol { InstitucionId = m.Inst, Nombre = "r-" + Guid.NewGuid().ToString("N"), EsAdmin = false };
        db.Roles.Add(rol);
        await db.SaveChangesAsync();
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = usuario, RolId = rol.Id, InstitucionId = m.Inst });
        foreach (var (recurso, accion) in permisos)
        {
            var p = await db.Permisos.SingleAsync(x => x.Recurso == recurso && x.Accion == accion);
            db.RolPermisos.Add(new RolPermiso { RolId = rol.Id, PermisoId = p.Id, InstitucionId = m.Inst });
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task enviar_con_rubrica_crea_un_paquete_por_accion_y_queda_en_firma()
    {
        var rubrica = new Contador(new ClienteRubricaFalsoAccion());
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, rubrica);
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);

        var r = await Enviar(fab, m, acc.Values);
        Assert.Equal(0, r.GetProperty("noEnviadas").GetArrayLength());
        Assert.Equal(4, r.GetProperty("enviadas").GetArrayLength());
        Assert.All(r.GetProperty("enviadas").EnumerateArray(), e => Assert.Equal("EnFirma", e.GetProperty("estado").GetString()));
        Assert.Equal(4, rubrica.Paquetes);
        // Firmantes en orden de la cadena (Jefa, Rh), por cedula.
        Assert.All(rubrica.Datos, d => Assert.Equal(new[] { m.Jefa.Cedula, m.Rh.Cedula }, d.Firmantes.ToArray()));

        await using (var db = m.D.Admin())
        {
            var firmas = await db.SolicitudesFirma.AsNoTracking()
                .Where(x => x.InstitucionId == m.Inst && x.EntidadTipo == "accion_personal").ToListAsync();
            Assert.Equal(4, firmas.Count);
            Assert.All(firmas, f => Assert.Equal(TipoFirma.ResolucionAccionSalarial, f.Tipo));
            Assert.Equal(acc.Values.Order(), firmas.Select(f => f.EntidadId).Order());
            Assert.All(firmas, f => Assert.Equal(acc.Single(a => a.Value == f.EntidadId).Key, f.PersonaId));
            var bitacora = await db.Bitacora.AsNoTracking()
                .Where(x => x.InstitucionId == m.Inst && x.Accion == "accion_personal_en_firma").ToListAsync();
            Assert.Equal(4, bitacora.Count);
            Assert.All(bitacora, b => Assert.DoesNotContain("840000", b.ValorNuevo ?? ""));
        }
        foreach (var id in acc.Values) Assert.Equal("EnFirma", await Estado(id));
        Assert.Equal(8L, await Valor("SELECT count(*) FROM aprobacion_accion WHERE institucion_id = @i", ("i", m.Inst)));
    }

    [Fact]
    public async Task rubrica_caida_deja_pendiente_de_enviar()
    {
        var falso = new ClienteRubricaFalsoAccion { ErrorEstado = 502 };
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);

        var r = await Enviar(fab, m, acc.Values);
        Assert.Equal(0, r.GetProperty("enviadas").GetArrayLength());
        var fallidas = r.GetProperty("noEnviadas").EnumerateArray().ToList();
        Assert.Equal(4, fallidas.Count);
        Assert.All(fallidas, f => Assert.Equal("rubrica_error", f.GetProperty("codigo").GetString()));
        Assert.DoesNotContain("840000", r.GetRawText());
        foreach (var id in acc.Values) Assert.Equal("PendienteEnviar", await Estado(id));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM solicitud_firma WHERE institucion_id = @i", ("i", m.Inst)));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM aprobacion_accion WHERE institucion_id = @i", ("i", m.Inst)));
    }

    [Fact]
    public async Task cierre_rubrica_aplica_en_los_dos_esquemas_sin_usuario()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var accion = acc[m.P2.Id];

        var docId = await CerrarComoCallback(s, fab, m, accion, m.P2.Id);

        Assert.Equal("Aprobada", await Estado(accion));
        Assert.Equal(docId, await Valor("SELECT resolucion_documento_id FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        Assert.Null(await Valor("SELECT resuelto_por FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        Assert.NotNull(await Valor("SELECT aplicado_en FROM planilla.salario_reconocido WHERE accion_id = @a AND anulado_en IS NULL", ("a", accion)));
        Assert.Null(await Valor("SELECT aplicado_por FROM planilla.salario_reconocido WHERE accion_id = @a AND anulado_en IS NULL", ("a", accion)));
        Assert.Equal(m.Rh.UsuarioId, await Valor(
            "SELECT resuelto_por FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global' AND estado = 'Aprobado'", ("p", m.P2.Id)));
        Assert.Equal(SemillaAumentoEscala.A2,
            await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE id = @id", ("id", m.P2.PerfilId!.Value)) is DateOnly h ? h : default);

        // El PDF con montos se archiva como confidencial (la compuerta del Inc 18 lo esconde del listado comun).
        Assert.Equal("confidencial", await Valor("SELECT confidencialidad FROM documento WHERE id = @id", ("id", docId)));
        Assert.Equal("resolucion-accion-salarial-firmada", await Valor(
            "SELECT t.codigo FROM documento d JOIN tipo_documental t ON t.id = d.tipo_documental_id WHERE d.id = @id", ("id", docId)));
    }

    [Fact]
    public async Task firmante_sin_usuario_queda_pendiente()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var accion = acc[m.P2.Id];
        // El ultimo firmante (Rh) se queda sin usuario: el cierre no puede resolver quien firma el traslado.
        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = NULL WHERE id = {0}", m.Rh.UsuarioId);
        var perfilesAntes = await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id));

        var docId = await CerrarComoCallback(s, fab, m, accion, m.P2.Id);

        Assert.Equal("FirmadaPendienteAplicar", await Estado(accion));
        Assert.Equal(MotivoMismaPersona, await Valor("SELECT motivo_rechazo FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        Assert.Equal(docId, await Valor("SELECT resolucion_documento_id FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        // Nada escrito en planilla: la fila sin aplicar, el perfil Compuesto abierto, sin Global y los pluses abiertos.
        Assert.Null(await Valor("SELECT aplicado_en FROM planilla.salario_reconocido WHERE accion_id = @a AND anulado_en IS NULL", ("a", accion)));
        Assert.Equal(perfilesAntes, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE id = @id", ("id", m.P2.PerfilId!.Value)));
        foreach (var c in m.P2.Componentes)
            Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c.Id)));
    }

    [Fact]
    public async Task resolucion_salarial_archivada_solo_la_ven_planilla_ver_o_firmantes()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var docId = await CerrarComoCallback(s, fab, m, acc[m.P1.Id], m.P1.Id);

        // Para este tipo documental la regla REEMPLAZA a la de confidencialidad: planilla.ver o firmante (mas el alcance de
        // personas.ver); discapacidad.ver no hace falta ni alcanza, y el admin no pasa por bypass.
        (string, string)[] expediente = [("personas", "ver"), ("personas", "ver.todas")];
        await Permisos(m, m.Ver, expediente);           // planilla.ver, sin discapacidad.ver
        await Permisos(m, m.Jefa.UsuarioId, expediente); // firmante, sin planilla.ver ni discapacidad.ver
        var ajeno = await m.D.Usuario(m.Inst, $"ajeno@{m.Codigo}.test", false, [.. expediente, ("discapacidad", "ver")]);

        async Task<bool> Ve(long usuario)
        {
            var c = m.D.Cliente(usuario, m.Inst);
            var lista = await Json(await c.GetAsync($"/personas/{m.P1.Id}/documentos"), HttpStatusCode.OK);
            var enLista = lista.EnumerateArray().Any(d => d.GetProperty("id").GetInt64() == docId);
            var descarga = await c.GetAsync($"/personas/{m.P1.Id}/documentos/{docId}");
            Assert.Equal(enLista, descarga.StatusCode == HttpStatusCode.OK);
            if (!enLista) Assert.Equal(HttpStatusCode.NotFound, descarga.StatusCode);
            return enLista;
        }

        Assert.True(await Ve(m.Ver));
        Assert.True(await Ve(m.Jefa.UsuarioId));
        Assert.False(await Ve(ajeno));
        Assert.False(await Ve(m.Admin)); // el bypass de administracion no da acceso a montos
    }

    // --- Autoservicio (/me/documentos): la persona ve su propia resolucion salarial una vez aplicada (decision del producto). ---

    private static async Task<(bool EnLista, HttpStatusCode Descarga)> EnMiExpediente(SemillaAumentoEscala.Mundo m, long usuario, long docId)
    {
        var c = m.D.Cliente(usuario, m.Inst);
        var lista = await Json(await c.GetAsync("/me/documentos"), HttpStatusCode.OK);
        return (lista.EnumerateArray().Any(d => d.GetProperty("id").GetInt64() == docId), (await c.GetAsync($"/me/documentos/{docId}")).StatusCode);
    }

    [Fact]
    public async Task la_destinataria_ve_su_propia_resolucion_aprobada_en_su_expediente()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var docId = await CerrarComoCallback(s, fab, m, acc[m.P1.Id], m.P1.Id);
        Assert.Equal("Aprobada", await Estado(acc[m.P1.Id]));
        var usuarioP1 = await m.D.UsuarioPoblacion(m.Inst, $"p1@{m.Codigo}.test", m.P1.Id);

        Assert.Equal((true, HttpStatusCode.OK), await EnMiExpediente(m, usuarioP1, docId));
    }

    [Fact]
    public async Task no_la_ve_mientras_la_accion_no_esta_aprobada()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        // Rh sin usuario: el traslado de P2 queda FirmadaPendienteAplicar, con la resolucion firmada ya archivada y ligada.
        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = NULL WHERE id = {0}", m.Rh.UsuarioId);
        var docId = await CerrarComoCallback(s, fab, m, acc[m.P2.Id], m.P2.Id);
        Assert.Equal("FirmadaPendienteAplicar", await Estado(acc[m.P2.Id]));
        var usuarioP2 = await m.D.UsuarioPoblacion(m.Inst, $"p2@{m.Codigo}.test", m.P2.Id);

        Assert.Equal((false, HttpStatusCode.NotFound), await EnMiExpediente(m, usuarioP2, docId));
    }

    [Fact]
    public async Task otra_persona_no_la_ve_en_su_expediente()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var docId = await CerrarComoCallback(s, fab, m, acc[m.P1.Id], m.P1.Id);
        var usuarioP3 = await m.D.UsuarioPoblacion(m.Inst, $"p3@{m.Codigo}.test", m.P3.Id);

        Assert.Equal((false, HttpStatusCode.NotFound), await EnMiExpediente(m, usuarioP3, docId));
    }

    [Fact]
    public async Task documento_confidencial_de_discapacidad_sigue_oculto_en_mi_expediente()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        long docId;
        await using (var db = m.D.Admin())
        {
            var tipo = new Gente360.Dominio.Catalogos.TipoDocumental
            {
                InstitucionId = m.Inst, Codigo = "dictamen-" + m.Codigo, Nombre = "Dictamen de discapacidad", Activo = true,
            };
            db.TiposDocumentales.Add(tipo);
            await db.SaveChangesAsync();
            var doc = new Gente360.Dominio.Documentos.Documento
            {
                InstitucionId = m.Inst, PersonaId = m.P1.Id, TipoDocumentalId = tipo.Id, Nombre = "dictamen.pdf", HuellaSha256 = new string('a', 64),
                ReferenciaObjeto = "no-existe/dictamen.pdf", TamanoBytes = 10, Fecha = DateTimeOffset.UtcNow,
                Confidencialidad = Gente360.Dominio.Documentos.NivelConfidencialidad.Confidencial,
            };
            db.Documentos.Add(doc);
            await db.SaveChangesAsync();
            docId = doc.Id;
        }
        var usuarioP1 = await m.D.UsuarioPoblacion(m.Inst, $"p1@{m.Codigo}.test", m.P1.Id);

        Assert.Equal((false, HttpStatusCode.NotFound), await EnMiExpediente(m, usuarioP1, docId));
    }

    /// <summary>Paquetes con codigo propio; el n-esimo (1-based) lanza HttpRequestException (red caida).</summary>
    private sealed class RubricaConFallaDeRed(int fallaEn) : IClienteRubrica
    {
        private int _n;
        public readonly List<string> Creados = [];
        public readonly List<string> Cancelados = [];

        public Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _n);
            if (n == fallaEn) throw new HttpRequestException("conexion rechazada");
            var codigo = "PKG-" + n;
            lock (Creados) Creados.Add(datos.ReferenciaExterna);
            return Task.FromResult(new PaqueteCreado(codigo, "https://firma.test/firmar/" + codigo));
        }

        public Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct) =>
            Task.FromResult(new EstadoPaqueteRubrica("EnProceso", []));
        public Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct) => throw new NotSupportedException();
        public Task CancelarAsync(string codigo, CancellationToken ct) { lock (Cancelados) Cancelados.Add(codigo); return Task.CompletedTask; }
    }

    [Fact]
    public async Task red_caida_en_una_accion_no_corta_el_lote()
    {
        var rubrica = new RubricaConFallaDeRed(fallaEn: 2);
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, rubrica);
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        var tres = acc.Values.Order().Take(3).ToList();

        var r = await Enviar(fab, m, tres);
        Assert.Equal(new[] { tres[0], tres[2] }, r.GetProperty("enviadas").EnumerateArray().Select(e => e.GetProperty("id").GetInt64()).ToArray());
        var fallo = Assert.Single(r.GetProperty("noEnviadas").EnumerateArray());
        Assert.Equal(tres[1], fallo.GetProperty("id").GetInt64());
        Assert.Equal("rubrica_error", fallo.GetProperty("codigo").GetString());

        Assert.Equal("EnFirma", await Estado(tres[0]));
        Assert.Equal("PendienteEnviar", await Estado(tres[1]));
        Assert.Equal("EnFirma", await Estado(tres[2]));
        // Ningun paquete vivo para la accion que fallo: ni en RUBRICA ni una SolicitudFirma local.
        Assert.DoesNotContain(rubrica.Creados, refe => refe.Contains($"-accion-{tres[1]}-"));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM solicitud_firma WHERE entidad_id = @id AND entidad_tipo = 'accion_personal'", ("id", tres[1])));
        Assert.Empty(rubrica.Cancelados);
    }

    [Fact]
    public async Task url_de_firma_salarial_solo_para_los_firmantes()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var accion = acc[m.P1.Id];

        async Task<JsonElement> Firma(long usuario) =>
            (await Json(await Cliente(fab, usuario, m.Inst).GetAsync($"/acciones-personal/{accion}"), HttpStatusCode.OK)).GetProperty("firma");

        Assert.Equal(JsonValueKind.String, (await Firma(m.Jefa.UsuarioId)).GetProperty("urlFirma").ValueKind);
        Assert.Equal(JsonValueKind.String, (await Firma(m.Rh.UsuarioId)).GetProperty("urlFirma").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await Firma(m.Calc)).GetProperty("urlFirma").ValueKind);  // remitente con planilla.calcular
        Assert.Equal(JsonValueKind.Null, (await Firma(m.Admin)).GetProperty("urlFirma").ValueKind); // admin de institucion
        Assert.Equal(JsonValueKind.Null, (await Firma(m.Admin)).GetProperty("codigo").ValueKind);   // ni el codigo que la reconstruye
        // Una accion no salarial sigue como siempre: lo cubre AccionFirmaFlujoTests (el proponente y el admin ven la url).

        // El otro canal: el 409 de /aprobar sobre una salarial EnFirma tampoco entrega el enlace a quien no firma.
        async Task<JsonElement> Aprobar409(long usuario) =>
            (await Json(await Cliente(fab, usuario, m.Inst).PostAprobarAsync($"/acciones-personal/{accion}/aprobar"), HttpStatusCode.Conflict))
                .GetProperty("urlFirma");
        Assert.Equal(JsonValueKind.String, (await Aprobar409(m.Jefa.UsuarioId)).ValueKind);
        Assert.Equal(JsonValueKind.String, (await Aprobar409(m.Rh.UsuarioId)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await Aprobar409(m.Admin)).ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await Cliente(fab, m.Calc, m.Inst).PostAprobarAsync($"/acciones-personal/{accion}/aprobar")).StatusCode);
        Assert.Equal("EnFirma", await Estado(accion));
    }

    // ----- Revision final (API I-1/I-2, pruebas I-1/I-2/I-4) -----

    [Fact]
    public async Task rechazar_en_firma_salarial_exige_un_firmante_que_no_sea_la_destinataria()
    {
        var rubrica = new RubricaConFallaDeRed(fallaEn: 0);
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, rubrica);
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var accion = acc[m.P1.Id];
        var cuerpo = new { motivo = "No procede" };
        Task<HttpResponseMessage> Rechazar(long usuario) => Cliente(fab, usuario, m.Inst).PostAsJsonAsync($"/acciones-personal/{accion}/rechazar", cuerpo);

        // El admin fuera de la cadena ya no rechaza por bypass (404, no le revela nada).
        Assert.Equal(HttpStatusCode.NotFound, (await Rechazar(m.Admin)).StatusCode);
        // La destinataria, aunque sea admin: 409.
        var adminP1 = await m.D.Usuario(m.Inst, $"admin-p1f@{m.Codigo}.test", admin: true);
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", m.P1.Id), ("u", adminP1));
        Assert.Equal(HttpStatusCode.Conflict, (await Rechazar(adminP1)).StatusCode);
        // Quien envio (no firma): 404.
        Assert.Equal(HttpStatusCode.NotFound, (await Rechazar(m.Calc)).StatusCode);
        Assert.Equal("EnFirma", await Estado(accion));
        Assert.Null(await Valor("SELECT anulado_en FROM planilla.salario_reconocido WHERE accion_id = @a", ("a", accion)));
        Assert.Empty(rubrica.Cancelados);

        // Un firmante si: Rechazada, paquete cancelado en RUBRICA y localmente, fila anulada.
        var codigo = (string)(await Valor("SELECT codigo_rubrica FROM solicitud_firma WHERE entidad_tipo = 'accion_personal' AND entidad_id = @a",
            ("a", accion)))!;
        var r = await Json(await Rechazar(m.Jefa.UsuarioId), HttpStatusCode.OK);
        Assert.Equal("Rechazada", r.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.Equal("Rechazada", await Estado(accion));
        Assert.NotNull(await Valor("SELECT anulado_en FROM planilla.salario_reconocido WHERE accion_id = @a", ("a", accion)));
        Assert.Equal("Cancelada", await Valor("SELECT estado FROM solicitud_firma WHERE entidad_tipo = 'accion_personal' AND entidad_id = @a",
            ("a", accion)));
        Assert.Equal(new[] { codigo }, rubrica.Cancelados);
    }

    [Fact]
    public async Task cierre_con_la_destinataria_como_ultimo_firmante_queda_pendiente()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var accion = acc[m.P2.Id];
        // El ultimo firmante del paquete resulta ser la propia destinataria (P2, con usuario).
        await Valor("UPDATE aprobacion_accion SET aprobador_persona_id = @p WHERE solicitud_id = @s AND orden = 2", ("p", m.P2.Id), ("s", accion));
        await m.D.UsuarioPoblacion(m.Inst, $"p2f@{m.Codigo}.test", m.P2.Id);
        var perfilesAntes = await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id));

        await CerrarComoCallback(s, fab, m, accion, m.P2.Id);

        Assert.Equal("FirmadaPendienteAplicar", await Estado(accion));
        Assert.Equal(MotivoMismaPersona, await Valor("SELECT motivo_rechazo FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        Assert.Null(await Valor("SELECT aplicado_en FROM planilla.salario_reconocido WHERE accion_id = @a AND anulado_en IS NULL", ("a", accion)));
        Assert.Equal(perfilesAntes, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE id = @id", ("id", m.P2.PerfilId!.Value)));
        foreach (var c in m.P2.Componentes)
            Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c.Id)));
    }

    [Fact]
    public async Task cierre_tras_ascenso_en_firma_anula_la_accion()
    {
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalsoAccion());
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        await Enviar(fab, m, acc.Values);
        var accion = acc[m.P1.Id];

        // Ascenso de P1 a la categoria D mientras su accion de escala esta EnFirma: el barrido no la toca (sigue en RUBRICA).
        var ascenso = await AccionesEscalaAplicacionTests.AccionMovimiento(m, m.P1.Id, Gente360.Dominio.Expediente.AccionesPersonal.ClaseMovimiento.Ascenso,
            await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        var r = await Json(await Cliente(fab, m.Jefa.UsuarioId, m.Inst).PostAprobarAsync($"/acciones-personal/{ascenso}/aprobar"), HttpStatusCode.OK);
        var nuevoNomb = r.GetProperty("solicitud").GetProperty("nombramientoResultanteId").GetInt64();
        Assert.Equal("EnFirma", await Estado(accion));

        // Al cerrarse la firma, la aplicacion detecta el cambio de categoria: se anula (la resolucion firmada se conserva).
        var docId = await CerrarComoCallback(s, fab, m, accion, m.P1.Id);
        Assert.Equal("Cancelada", await Estado(accion));
        Assert.Equal(AplicacionSalarioReconocido.MotivoCambioCategoria,
            await Valor("SELECT motivo_rechazo FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        Assert.Equal(docId, await Valor("SELECT resolucion_documento_id FROM solicitud_accion_personal WHERE id = @id", ("id", accion)));
        Assert.NotNull(await Valor("SELECT anulado_en FROM planilla.salario_reconocido WHERE accion_id = @a", ("a", accion)));
        Assert.Null(await Valor("SELECT aplicado_en FROM planilla.salario_reconocido WHERE accion_id = @a", ("a", accion)));
        var b = await s.EnAlcance<Gente360.Dominio.Planillas.Escala.ISalarioReconocido, Gente360.Dominio.Planillas.Escala.SalarioBase?>(m.Inst,
            l => l.BaseAsync(m.Inst, nuevoNomb, SemillaAumentoEscala.A2, CancellationToken.None));
        Assert.Equal(SemillaAumentoEscala.BaseD2, b!.Monto);
    }

    /// <summary>Espia de la persistencia de la firma: anota si el token puede cancelarse y falla al registrar la accion indicada.</summary>
    private sealed class FirmasEspia(ISolicitudFirmaRepositorio real, long? fallaPara) : ISolicitudFirmaRepositorio
    {
        public readonly List<bool> TokensCancelables = [];

        public Task CrearEnviadaAsync(SolicitudFirma s, long actorId, CancellationToken ct = default)
        {
            lock (TokensCancelables) TokensCancelables.Add(ct.CanBeCanceled);
            return s.EntidadId == fallaPara ? throw new InvalidOperationException("falla de prueba al registrar") : real.CrearEnviadaAsync(s, actorId, ct);
        }

        public Task<SolicitudFirma?> PorReferenciaAsync(long inst, string referencia, CancellationToken ct = default) => real.PorReferenciaAsync(inst, referencia, ct);
        public Task<int> ContarPorEntidadAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct = default) =>
            real.ContarPorEntidadAsync(inst, entidadTipo, entidadId, ct);
        public Task<SolicitudFirma?> ObtenerAsync(long inst, long id, CancellationToken ct = default) => real.ObtenerAsync(inst, id, ct);
        public Task<bool> MarcarFirmadaAsync(long inst, long id, long documentoId, Guid eventoId, CancellationToken ct = default) =>
            real.MarcarFirmadaAsync(inst, id, documentoId, eventoId, ct);
        public Task<bool> MarcarNoCompletadaAsync(long inst, long id, Guid eventoId, CancellationToken ct = default) =>
            real.MarcarNoCompletadaAsync(inst, id, eventoId, ct);
        public Task<bool> MarcarCanceladaAsync(long inst, long id, long actorId, CancellationToken ct = default) =>
            real.MarcarCanceladaAsync(inst, id, actorId, ct);
    }

    [Fact]
    public async Task fallo_al_registrar_tras_crear_paquete_lo_cancela_y_queda_pendiente()
    {
        var rubrica = new RubricaConFallaDeRed(fallaEn: 0);
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, rubrica);
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await Generar(s, m);
        var tres = acc.Values.Order().Take(3).ToList();
        FirmasEspia? espia = null;
        await using var f = fab.WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<ISolicitudFirmaRepositorio>(sp => espia = new FirmasEspia(
                ActivatorUtilities.CreateInstance<SolicitudFirmaRepositorio>(sp), tres[1]))));

        var r = await Enviar(f, m, tres);

        Assert.Equal(new[] { tres[0], tres[2] }, r.GetProperty("enviadas").EnumerateArray().Select(e => e.GetProperty("id").GetInt64()).ToArray());
        var fallo = Assert.Single(r.GetProperty("noEnviadas").EnumerateArray());
        Assert.Equal(tres[1], fallo.GetProperty("id").GetInt64());
        Assert.Equal("error_interno", fallo.GetProperty("codigo").GetString());
        Assert.DoesNotContain("840000", r.GetRawText());
        // El paquete de la fallida (el segundo creado) se cancelo en RUBRICA; nada local para ella.
        Assert.Equal(new[] { "PKG-2" }, rubrica.Cancelados);
        Assert.Contains(rubrica.Creados, refe => refe.Contains($"-accion-{tres[1]}-"));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM solicitud_firma WHERE entidad_id = @id AND entidad_tipo = 'accion_personal'", ("id", tres[1])));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM aprobacion_accion WHERE solicitud_id = @id", ("id", tres[1])));
        Assert.Equal("PendienteEnviar", await Estado(tres[1]));
        Assert.Equal("EnFirma", await Estado(tres[0]));
        Assert.Equal("EnFirma", await Estado(tres[2]));
        // Desde que existe el paquete, el registro no depende del token de la peticion (un corte del cliente no lo deja huerfano).
        Assert.NotNull(espia);
        Assert.Equal(3, espia!.TokensCancelables.Count);
        Assert.All(espia.TokensCancelables, t => Assert.False(t));
    }
}
