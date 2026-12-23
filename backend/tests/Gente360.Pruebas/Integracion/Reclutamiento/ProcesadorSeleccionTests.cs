using Gente360.Dominio.Expediente;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Documentos;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Reclutamiento;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

public class ProcesadorSeleccionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed class ClienteDescargas : IClienteReclutamiento
    {
        public List<string> Descargas { get; } = [];
        public HashSet<string> Faltan { get; } = [];
        public Task<EstadoRs> EstadoAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> u, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> p, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? d, CancellationToken ct) => throw new NotSupportedException();
        public Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string c, CancellationToken ct) => throw new NotSupportedException();
        public Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string url, CancellationToken ct)
        {
            Descargas.Add(url);
            if (Faltan.Contains(url)) throw new ErrorReclutamientoException(404, "no existe");
            return Task.FromResult((System.Text.Encoding.UTF8.GetBytes("%PDF-" + url), "application/pdf"));
        }
        public Task ConfirmarIngresoAsync(string c, IngresoRs i, CancellationToken ct) => throw new NotSupportedException();
    }

    private static SeleccionadoRs Dto(string concurso, string resultado = "adjudicado", string cargo = "Profesional 1",
        string cedula = "1-1111-1111", params DocumentoRs[] docs) =>
        new(concurso, "externo", resultado, "2026-12-20T03:44:08Z", null, resultado == "desierto" ? "sin elegibles" : null,
            new SeleccionadoPlazaRs("P-1", cargo, null, null, null, null, null),
            new SeleccionadoPersonaRs("CAND-1", "Ana Maria Mora Solano", cedula, "ana@x.cr", "8888-0000", "Heredia", null, null, docs),
            90.4m, null, null);

    private static DocumentoRs Doc(string id, bool tiene = true) =>
        new(id, "titulo", "Titulo " + id, null, null, null, null, tiene, tiene ? "/documentos/" + id + "/archivo.pdf" : null, null, null, null);

    private static readonly string Ruta = Path.Combine(Path.GetTempPath(), "gente360-proc-" + Guid.NewGuid().ToString("N"));

    private static ProcesadorSeleccion Crear(Gente360DbContext db, ClienteDescargas cli)
    {
        var sp = new ServiceCollection().AddSingleton<IClienteReclutamiento>(cli).BuildServiceProvider();
        var almacen = new AlmacenObjetosLocal(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Almacen:Ruta"] = Ruta }).Build());
        return new ProcesadorSeleccion(new SeleccionReclutamientoRepositorio(db), TimeProvider.System, db,
            new PersonaRepositorio(db), new DocumentoRepositorio(db), almacen, sp);
    }

    private Task Procesar(long inst, ClienteDescargas cli, SeleccionadoRs dto, string json = "{}")
    {
        var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        return Crear(db, cli).ProcesarAsync(dto.Concurso!, inst, dto, json, default).ContinueWith(t => { db.Dispose(); t.GetAwaiter().GetResult(); });
    }

    [Fact]
    public async Task Adjudicado_nuevo_crea_Pendiente_con_payload_y_reentrega_actualiza_sin_duplicar_persona()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-1");
        var cli = new ClienteDescargas();
        await Procesar(inst, cli, Dto("C-1"), "{\"v\":1}");
        await Procesar(inst, cli, Dto("C-1", cargo: "Profesional 2"), "{\"v\":2}");

        await using var chk = d.Admin();
        var s = await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(EstadoLocalSeleccion.Pendiente, s.EstadoLocal);
        Assert.Equal("Profesional 2", s.Cargo);
        Assert.Contains("2", s.Payload);
        Assert.Equal(90, s.Puntaje);
        Assert.NotNull(s.PersonaId);
        Assert.Equal(1, await chk.Personas.CountAsync(x => x.InstitucionId == inst));
    }

    [Fact]
    public async Task Fila_terminal_Nombrado_no_se_pisa_en_reentrega()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-2");
        var cli = new ClienteDescargas();
        await Procesar(inst, cli, Dto("C-2"), "{\"v\":1}");
        await using (var adm = d.Admin())
        {
            var s = await adm.SeleccionesReclutamiento.SingleAsync(x => x.InstitucionId == inst);
            s.EstadoLocal = EstadoLocalSeleccion.Nombrado;
            await adm.SaveChangesAsync();
        }
        await Procesar(inst, cli, Dto("C-2", cargo: "OTRO"), "{\"v\":99}");

        await using var chk = d.Admin();
        var r = await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(EstadoLocalSeleccion.Nombrado, r.EstadoLocal);
        Assert.Equal("Profesional 1", r.Cargo);
        Assert.DoesNotContain("99", r.Payload);
    }

    [Fact]
    public async Task Cedula_existente_liga_la_persona_sin_crear_otra()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-3");
        long existente;
        await using (var adm = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, NumeroIdentificacion = "1-1111-1111", Nombre = "Ana", PrimerApellido = "Mora",
                Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
                FechaCreacion = DateTimeOffset.UtcNow,
            };
            adm.Personas.Add(p);
            await adm.SaveChangesAsync();
            existente = p.Id;
        }
        await Procesar(inst, new ClienteDescargas(), Dto("C-3"));

        await using var chk = d.Admin();
        Assert.Equal(1, await chk.Personas.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(existente, (await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst)).PersonaId);
    }

    [Fact]
    public async Task Cedula_nueva_crea_el_expediente_con_los_campos_mapeados_y_lo_liga()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-4");
        await Procesar(inst, new ClienteDescargas(), Dto("C-4"));

        await using var chk = d.Admin();
        var p = await chk.Personas.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal("1-1111-1111", p.NumeroIdentificacion);
        Assert.Equal("Ana Maria", p.Nombre);
        Assert.Equal("Mora", p.PrimerApellido);
        Assert.Equal("Solano", p.SegundoApellido);
        Assert.Equal("ana@x.cr", p.Correo);
        Assert.Equal("8888-0000", p.Telefono);
        Assert.Equal("Heredia", p.Direccion);
        Assert.Equal(p.Id, (await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst)).PersonaId);
    }

    [Fact]
    public async Task Documento_con_404_se_omite_y_los_demas_se_adjuntan_sin_duplicar_en_reproceso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-5");
        var cli = new ClienteDescargas();
        cli.Faltan.Add("/documentos/d2/archivo.pdf");
        var dto = Dto("C-5", docs: [Doc("d1"), Doc("d2"), Doc("d3"), Doc("d4", tiene: false)]);

        await Procesar(inst, cli, dto);
        await Procesar(inst, cli, dto);

        await using var chk = d.Admin();
        var docs = await chk.Documentos.AsNoTracking().Where(x => x.InstitucionId == inst).OrderBy(x => x.Nombre).ToListAsync();
        Assert.Equal(2, docs.Count);
        Assert.All(docs, x => Assert.Equal("reclutamiento", x.EntidadTipo));
        Assert.Contains(docs, x => x.Nombre.Contains("d1"));
        Assert.Contains(docs, x => x.Nombre.Contains("d3"));
        // 1a pasada: d1,d2(404),d3. 2a pasada: solo reintenta d2 (el 404 no quedo adjunto); d1/d3 no se re-descargan.
        Assert.Equal(1, cli.Descargas.Count(u => u.Contains("d1")));
        Assert.Equal(1, cli.Descargas.Count(u => u.Contains("d3")));
        Assert.DoesNotContain(cli.Descargas, u => u.Contains("d4"));
    }

    [Fact]
    public async Task Desierto_deja_fila_Desierto_con_motivo_sin_persona_ni_descargas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-6");
        var cli = new ClienteDescargas();
        await Procesar(inst, cli, Dto("C-6", resultado: "desierto", docs: [Doc("d1")]));

        await using var chk = d.Admin();
        var s = await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(EstadoLocalSeleccion.Desierto, s.EstadoLocal);
        Assert.Equal("sin elegibles", s.Motivo);
        Assert.Null(s.PersonaId);
        Assert.Equal(0, await chk.Personas.CountAsync(x => x.InstitucionId == inst));
        Assert.Empty(cli.Descargas);
    }

    /// <summary>Simula al perdedor de una carrera: no ve la fila de la otra entrega al leer, asi que intenta INSERT.</summary>
    private sealed class RepoCiego(ISeleccionReclutamientoRepositorio real) : ISeleccionReclutamientoRepositorio
    {
        public Task<SeleccionReclutamiento?> ObtenerAsync(long inst, string concurso, CancellationToken ct) => Task.FromResult<SeleccionReclutamiento?>(null);
        public Task<IReadOnlyList<SeleccionReclutamiento>> ListarAsync(long inst, EstadoLocalSeleccion? estado, CancellationToken ct) => real.ListarAsync(inst, estado, ct);
        public Task AgregarAsync(SeleccionReclutamiento s, CancellationToken ct) => real.AgregarAsync(s, ct);
        public Task ActualizarAsync(SeleccionReclutamiento s, CancellationToken ct) => real.ActualizarAsync(s, ct);
    }

    [Fact]
    public async Task Primera_entrega_concurrente_del_mismo_concurso_no_lanza_ni_duplica()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-race");
        var cli = new ClienteDescargas();
        await Procesar(inst, cli, Dto("C-R"), "{\"v\":1}"); // el ganador ya inserto

        using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var sp = new ServiceCollection().AddSingleton<IClienteReclutamiento>(cli).BuildServiceProvider();
        var almacen = new AlmacenObjetosLocal(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Almacen:Ruta"] = Ruta }).Build());
        var perdedor = new ProcesadorSeleccion(new RepoCiego(new SeleccionReclutamientoRepositorio(db)), TimeProvider.System, db,
            new PersonaRepositorio(db), new DocumentoRepositorio(db), almacen, sp);
        await perdedor.ProcesarAsync("C-R", inst, Dto("C-R"), "{\"v\":2}", default); // 23505 tragado: no lanza

        await using var chk = d.Admin();
        Assert.Equal(1, await chk.SeleccionesReclutamiento.CountAsync(x => x.InstitucionId == inst));
    }
}
