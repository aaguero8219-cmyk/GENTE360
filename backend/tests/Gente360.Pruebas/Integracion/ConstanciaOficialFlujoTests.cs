using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Firma;
using Gente360.Infraestructura.Constancias;
using Gente360.Infraestructura.Firma;
using Gente360.Infraestructura.Notificaciones;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

/// <summary>Cliente de RUBRICA FALSO: registra la ultima llamada a CrearPaquete y puede simular un fallo HTTP (p. ej. 400).</summary>
public sealed class ClienteRubricaFalso : IClienteRubrica
{
    public int? ErrorEstado;
    public byte[]? UltimoPdf;
    public string? UltimoNombre;
    public DatosPaquete? UltimosDatos;
    public PaqueteCreado Respuesta = new("PKG-FALSO", "https://firma.test/f/PKG-FALSO");

    public Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct)
    {
        UltimoPdf = pdf;
        UltimoNombre = nombreArchivo;
        UltimosDatos = datos;
        if (ErrorEstado is int e) throw new ErrorRubricaException(e, "cedulas desconocidas");
        return Task.FromResult(Respuesta);
    }

    public Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct) => throw new NotSupportedException();
    public Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct) => throw new NotSupportedException();
    public Task CancelarAsync(string codigo, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>API en entorno Testing con RUBRICA habilitada, auth de cabeceras (EsquemaPrueba) y el cliente RUBRICA falso.</summary>
public sealed class FabricaFirmaOficial(string cadenaApp, IClienteRubrica cliente) : WebApplicationFactory<Program>
{
    public const string UrlRetornoBase = "https://gente360.test/firma/retorno";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Gente360"] = cadenaApp,
                ["Almacen:Ruta"] = FabricaApi.RutaAlmacen,
                ["Jwt:Secreto"] = "secreto-de-pruebas-solo-para-tests-0123456789",
                ["Rubrica:Habilitado"] = "true",
                ["Rubrica:BaseUrl"] = "http://localhost:9",
                ["Rubrica:UrlRetornoBase"] = UrlRetornoBase,
                ["Rubrica:CodigoSistema"] = "gente360",
            }));
        builder.ConfigureTestServices(s =>
        {
            s.AddAuthentication(EsquemaPrueba.Nombre)
                .AddScheme<AuthenticationSchemeOptions, EsquemaPrueba>(EsquemaPrueba.Nombre, _ => { });
            // Ultima registracion gana: reemplaza el cliente SALIENTE real por el falso (GetService lo resuelve).
            s.AddSingleton<IClienteRubrica>(cliente);
        });
    }
}

public class ConstanciaOficialFlujoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed class RelojFijo(DateOnly hoy) : Gente360.Dominio.Comun.IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private static readonly DateTimeOffset Ahora = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private record CrearPeticion(string Tipo);
    private record RechazarPeticion(string? Motivo);
    private record OficialDto(long Id, long PersonaId, string Tipo, string Estado, DateTimeOffset FechaSolicitud,
        DateTimeOffset? FechaFirma, bool TienePdfFirmado, string? MotivoRechazo);
    private record EmitidoDto(string UrlFirma, string Codigo, long SolicitudFirmaId, string Referencia);

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula, bool activo = true)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = activo ? EstadoPersona.Activo : EstadoPersona.Pasivo,
            FechaIngreso = new DateOnly(2019, 2, 1), FechaBaseAntiguedad = new DateOnly(2019, 2, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Nombramiento(DatosTenant d, long inst, long persona)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "Analista", Clase = "Profesional 1",
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad,
            VigenciaDesde = new DateOnly(2019, 2, 1), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<long> SembrarSolicitud(DatosTenant d, long inst, long persona,
        TipoConstancia tipo = TipoConstancia.Laboral, EstadoConstanciaOficial estado = EstadoConstanciaOficial.Solicitada)
    {
        await using var db = d.Admin();
        var s = new SolicitudConstanciaOficial
        {
            InstitucionId = inst, PersonaId = persona, Tipo = tipo, Estado = estado, SolicitadaPor = 1,
            FechaSolicitud = DateTimeOffset.UtcNow,
        };
        db.SolicitudesConstanciaOficial.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static HttpClient Cliente(FabricaFirmaOficial fab, long usuario, long inst)
    {
        var c = fab.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    private static async Task<SolicitudFirma?> FirmaDe(DatosTenant d, long inst, long solId)
    {
        await using var db = d.Admin();
        return await db.SolicitudesFirma.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.EntidadTipo == "constancia" && x.EntidadId == solId);
    }

    // --- Step 1: solicitar ---

    [Fact]
    public async Task Funcionario_solicita_una_vez_y_la_segunda_pendiente_del_mismo_tipo_devuelve_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-sol");
        var funcionario = await Persona(d, inst, "cof-sol-f");
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalso());
        var c = Cliente(fab, await d.UsuarioPoblacion(inst, "f@cof-sol.test", funcionario), inst);

        var r1 = await c.PostAsJsonAsync("/me/constancias/oficiales", new CrearPeticion("Laboral"));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var dto = (await r1.Content.ReadFromJsonAsync<OficialDto>())!;
        Assert.Equal("Solicitada", dto.Estado);
        Assert.Equal(funcionario, dto.PersonaId);

        // Segunda pendiente del mismo (persona, tipo) -> 409.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/constancias/oficiales", new CrearPeticion("Laboral"))).StatusCode);
        // Otro tipo si se puede.
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/me/constancias/oficiales", new CrearPeticion("Salarial"))).StatusCode);

        var lista = (await c.GetFromJsonAsync<List<OficialDto>>("/me/constancias/oficiales"))!;
        Assert.Equal(2, lista.Count);
        Assert.All(lista, x => Assert.Equal(funcionario, x.PersonaId));
    }

    // --- Step 2: emitir (happy path) ---

    [Fact]
    public async Task Rh_emite_crea_solicitud_firma_del_funcionario_pasa_a_enfirma_y_devuelve_urlfirma()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-emite");
        var funcionario = await Persona(d, inst, "cof-emite-f");
        await Nombramiento(d, inst, funcionario);
        var rhPersona = await Persona(d, inst, "cof-emite-rh");
        var rhUsuario = await d.UsuarioPoblacion(inst, "rh@cof-emite.test", rhPersona, ("constancias", "emitir"));
        var solId = await SembrarSolicitud(d, inst, funcionario);

        var falso = new ClienteRubricaFalso();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var rh = Cliente(fab, rhUsuario, inst);

        var r = await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/emitir", new { });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var emitido = (await r.Content.ReadFromJsonAsync<EmitidoDto>())!;
        Assert.Equal("https://firma.test/f/PKG-FALSO", emitido.UrlFirma);
        Assert.Equal($"g360-{inst}-const-{solId}-1", emitido.Referencia);

        // El cliente RUBRICA recibio la cedula del RH, una urlRetorno dentro de la base y un PDF real.
        Assert.NotNull(falso.UltimosDatos);
        Assert.Equal(new[] { "cof-emite-rh" }, falso.UltimosDatos!.Firmantes.ToArray());
        Assert.StartsWith(FabricaFirmaOficial.UrlRetornoBase, falso.UltimosDatos.UrlRetorno);
        Assert.Equal(emitido.Referencia, falso.UltimosDatos.ReferenciaExterna);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(falso.UltimoPdf!, 0, 4));

        // La SolicitudFirma lleva la persona del FUNCIONARIO (no el RH) y queda Enviada.
        var firma = (await FirmaDe(d, inst, solId))!;
        Assert.Equal(funcionario, firma.PersonaId);
        Assert.Equal(TipoFirma.ConstanciaOficial, firma.Tipo);
        Assert.Equal(EstadoFirma.Enviada, firma.Estado);
        Assert.Equal("PKG-FALSO", firma.CodigoRubrica);

        // La solicitud de constancia pasa a EnFirma, ligada a la firma y al RH emisor.
        await using var db = d.Admin();
        var sol = await db.SolicitudesConstanciaOficial.AsNoTracking().SingleAsync(x => x.Id == solId);
        Assert.Equal(EstadoConstanciaOficial.EnFirma, sol.Estado);
        Assert.Equal(firma.Id, sol.SolicitudFirmaId);
        Assert.Equal(rhUsuario, sol.EmitidaPor);
    }

    // --- Step 2: RUBRICA 400 -> falla en firme, queda Solicitada ---

    [Fact]
    public async Task Si_rubrica_responde_400_el_emitir_falla_y_la_solicitud_queda_en_solicitada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-400");
        var funcionario = await Persona(d, inst, "cof-400-f");
        await Nombramiento(d, inst, funcionario);
        var rhPersona = await Persona(d, inst, "cof-400-rh");
        var rhUsuario = await d.UsuarioPoblacion(inst, "rh@cof-400.test", rhPersona, ("constancias", "emitir"));
        var solId = await SembrarSolicitud(d, inst, funcionario);

        var falso = new ClienteRubricaFalso { ErrorEstado = 400 };
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var rh = Cliente(fab, rhUsuario, inst);

        var r = await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/emitir", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);

        // Nada creado y la solicitud intacta: queda Solicitada (no EnFirma).
        Assert.Null(await FirmaDe(d, inst, solId));
        await using var db = d.Admin();
        var sol = await db.SolicitudesConstanciaOficial.AsNoTracking().SingleAsync(x => x.Id == solId);
        Assert.Equal(EstadoConstanciaOficial.Solicitada, sol.Estado);
    }

    // --- Step 2: RH sin cedula -> 422 (antes de llamar a RUBRICA) ---

    [Fact]
    public async Task Rh_sin_persona_ligada_devuelve_422_sin_llamar_a_rubrica()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-422");
        var funcionario = await Persona(d, inst, "cof-422-f");
        await Nombramiento(d, inst, funcionario);
        var rhUsuario = await d.UsuarioPoblacion(inst, "rh@cof-422.test", null, ("constancias", "emitir"));
        var solId = await SembrarSolicitud(d, inst, funcionario);

        var falso = new ClienteRubricaFalso();
        using var fab = new FabricaFirmaOficial(pg.CadenaApp, falso);
        var rh = Cliente(fab, rhUsuario, inst);

        var r = await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/emitir", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Null(falso.UltimosDatos); // nunca se llamo a RUBRICA
        Assert.Null(await FirmaDe(d, inst, solId));
    }

    // --- Step 2: guard anti doble-emision ---

    [Fact]
    public async Task Emitir_dos_veces_la_misma_solicitud_devuelve_409_la_segunda()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-doble");
        var funcionario = await Persona(d, inst, "cof-doble-f");
        await Nombramiento(d, inst, funcionario);
        var rhPersona = await Persona(d, inst, "cof-doble-rh");
        var rhUsuario = await d.UsuarioPoblacion(inst, "rh@cof-doble.test", rhPersona, ("constancias", "emitir"));
        var solId = await SembrarSolicitud(d, inst, funcionario);

        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalso());
        var rh = Cliente(fab, rhUsuario, inst);

        Assert.Equal(HttpStatusCode.OK, (await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/emitir", new { })).StatusCode);
        // Ya EnFirma: la segunda no crea otro paquete.
        Assert.Equal(HttpStatusCode.Conflict, (await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/emitir", new { })).StatusCode);
        Assert.Equal(1, await ContarFirmas(d, inst, solId));
    }

    private static async Task<int> ContarFirmas(DatosTenant d, long inst, long solId)
    {
        await using var db = d.Admin();
        return await db.SolicitudesFirma.CountAsync(x => x.InstitucionId == inst && x.EntidadId == solId && x.EntidadTipo == "constancia");
    }

    // --- Step 2: rechazar ---

    [Fact]
    public async Task Rh_rechaza_con_motivo_y_sin_motivo_es_422()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-rech");
        var funcionario = await Persona(d, inst, "cof-rech-f");
        var rhUsuario = await d.UsuarioPoblacion(inst, "rh@cof-rech.test", null, ("constancias", "emitir"));
        var solId = await SembrarSolicitud(d, inst, funcionario);

        using var fab = new FabricaFirmaOficial(pg.CadenaApp, new ClienteRubricaFalso());
        var rh = Cliente(fab, rhUsuario, inst);

        Assert.Equal((HttpStatusCode)422, (await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/rechazar", new RechazarPeticion("  "))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAsJsonAsync($"/constancias/oficiales/{solId}/rechazar", new RechazarPeticion("Datos incompletos"))).StatusCode);

        await using var db = d.Admin();
        var sol = await db.SolicitudesConstanciaOficial.AsNoTracking().SingleAsync(x => x.Id == solId);
        Assert.Equal(EstadoConstanciaOficial.Rechazada, sol.Estado);
        Assert.Equal("Datos incompletos", sol.MotivoRechazo);
    }

    // --- Step 3: cierre Completada ---

    [Fact]
    public async Task Cierre_completada_liga_documento_pasa_a_firmada_y_notifica_al_funcionario()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-cierre-ok");
        var funcionario = await Persona(d, inst, "cof-cierre-ok-f");
        var usuarioFuncionario = await d.UsuarioPoblacion(inst, "f@cof-cierre-ok.test", funcionario);
        long solId;
        await using (var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var repo = new SolicitudConstanciaOficialRepositorio(app);
            var s = new SolicitudConstanciaOficial
            {
                InstitucionId = inst, PersonaId = funcionario, Tipo = TipoConstancia.Laboral, SolicitadaPor = 1,
                FechaSolicitud = DateTimeOffset.UtcNow,
            };
            await repo.CrearSolicitadaAsync(s, 1);
            solId = s.Id;
            Assert.True(await repo.MarcarEnFirmaAsync(inst, solId, 77, 9));
        }

        await using (var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var cierre = new CierreConstanciaOficial(new SolicitudConstanciaOficialRepositorio(app), new RelojFijo(new DateOnly(2026, 12, 4)));
            var firma = new SolicitudFirma { InstitucionId = inst, PersonaId = funcionario, Tipo = TipoFirma.ConstanciaOficial, EntidadTipo = "constancia", EntidadId = solId };
            await cierre.CerrarCompletadaAsync(inst, firma, documentoFirmadoId: 4242);
        }

        await using (var db = d.Admin())
        {
            var sol = await db.SolicitudesConstanciaOficial.AsNoTracking().SingleAsync(x => x.Id == solId);
            Assert.Equal(EstadoConstanciaOficial.Firmada, sol.Estado);
            Assert.Equal(4242, sol.DocumentoFirmadoId);
            Assert.NotNull(sol.FechaFirma);
        }

        // Notifica constancia_oficial_firmada al funcionario (via bitacora -> generador de eventos).
        await GenerarEventos(inst);
        await using (var db = d.Admin())
        {
            Assert.Contains(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync(),
                n => n.Tipo == "constancia_oficial_firmada" && n.UsuarioId == usuarioFuncionario);
        }
    }

    // --- Step 3: cierre No completada ---

    [Fact]
    public async Task Cierre_no_completada_deja_rastro_vuelve_a_pendiente_y_notifica()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cof-cierre-nc");
        var funcionario = await Persona(d, inst, "cof-cierre-nc-f");
        var usuarioFuncionario = await d.UsuarioPoblacion(inst, "f@cof-cierre-nc.test", funcionario);
        long solId;
        await using (var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var repo = new SolicitudConstanciaOficialRepositorio(app);
            var s = new SolicitudConstanciaOficial
            {
                InstitucionId = inst, PersonaId = funcionario, Tipo = TipoConstancia.Laboral, SolicitadaPor = 1,
                FechaSolicitud = DateTimeOffset.UtcNow,
            };
            await repo.CrearSolicitadaAsync(s, 1);
            solId = s.Id;
            Assert.True(await repo.MarcarEnFirmaAsync(inst, solId, 78, 9));
        }

        await using (var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var cierre = new CierreConstanciaOficial(new SolicitudConstanciaOficialRepositorio(app), new RelojFijo(new DateOnly(2026, 12, 4)));
            var firma = new SolicitudFirma { InstitucionId = inst, PersonaId = funcionario, Tipo = TipoFirma.ConstanciaOficial, EntidadTipo = "constancia", EntidadId = solId };
            await cierre.CerrarNoCompletadaAsync(inst, firma);
        }

        await using (var db = d.Admin())
        {
            var sol = await db.SolicitudesConstanciaOficial.AsNoTracking().SingleAsync(x => x.Id == solId);
            // "Queda pendiente": vuelve a Solicitada para que RH re-emita; rastro en bitacora.
            Assert.Equal(EstadoConstanciaOficial.Solicitada, sol.Estado);
            Assert.Null(sol.SolicitudFirmaId);
            Assert.Contains(await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == inst && x.EntidadId == solId.ToString()).Select(x => x.Accion).ToListAsync(),
                a => a == "constancia_oficial_firma_no_completada");
        }

        await GenerarEventos(inst);
        await using (var db = d.Admin())
        {
            Assert.Contains(await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync(),
                n => n.Tipo == "firma_no_completada" && n.UsuarioId == usuarioFuncionario);
        }
    }

    private async Task GenerarEventos(long inst)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var gen = new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db));
        await gen.GenerarEventosAsync(inst, Ahora);
    }
}
