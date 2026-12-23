using Gente360.Api.Reclutamiento;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gente360.Pruebas.Unidad.Reclutamiento;

public class ReclutamientoWorkerTests
{
    private sealed class ClienteFalso : IClienteReclutamiento
    {
        public int LlamadasPendientes;
        public List<string> Pendientes = ["C-1", "C-2"];
        public Task<EstadoRs> EstadoAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> u, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> p, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? desde, CancellationToken ct)
        {
            LlamadasPendientes++;
            return Task.FromResult<IReadOnlyList<SeleccionadoRs>>(Pendientes.Select(c => Dto(c)).ToList());
        }
        public Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, CancellationToken ct) =>
            Task.FromResult((Dto(concurso), "{\"concurso\":\"" + concurso + "\"}"));
        public Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string u, CancellationToken ct) => throw new NotSupportedException();
        public Task ConfirmarIngresoAsync(string c, IngresoRs i, CancellationToken ct) => throw new NotSupportedException();
        private static SeleccionadoRs Dto(string c) => new(c, null, "Seleccionado", null, null, null, null, null, null, null, null);
    }

    private sealed class ProcesadorFalso : IProcesadorSeleccion
    {
        public List<(string Concurso, long Inst)> Llamadas = [];
        public string? FallaEn;
        public long? TenantVisto;
        public Func<long?>? LeerTenant;
        public ProcesadorFalso(Func<long?>? leer = null) { LeerTenant = leer; }
        public Task ProcesarAsync(string concurso, long institucionId, SeleccionadoRs dto, string json, CancellationToken ct)
        {
            TenantVisto = LeerTenant?.Invoke();
            Llamadas.Add((concurso, institucionId));
            if (concurso == FallaEn) throw new InvalidOperationException("boom");
            return Task.CompletedTask;
        }
    }

    private sealed class SincronizadorFalso : ISincronizadorReclutamiento
    {
        public int Llamadas;
        public Task<ResultadoSync> SincronizarTodoAsync(CancellationToken ct)
        {
            Llamadas++;
            return Task.FromResult(new ResultadoSync(1, 2, []));
        }
    }

    private sealed class EntornoFalso : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RelojFalso : TimeProvider { }

    private static (ReclutamientoWorker w, ClienteFalso c, ProcesadorFalso p, SincronizadorFalso s) Armar(bool habilitado, long inst)
    {
        var c = new ClienteFalso();
        var p = new ProcesadorFalso();

        var s = new SincronizadorFalso();
        var sc = new ServiceCollection();
        sc.AddScoped<ContextoInstitucionPeticion>();
        sc.AddSingleton<IClienteReclutamiento>(c);
        sc.AddScoped<IProcesadorSeleccion>(sp => { var ctx = sp.GetRequiredService<ContextoInstitucionPeticion>(); p.LeerTenant = () => ctx.InstitucionId; return p; });
        sc.AddSingleton<ISincronizadorReclutamiento>(s);
        var sp = sc.BuildServiceProvider();
        var opc = Options.Create(new ReclutamientoOpciones { Habilitado = habilitado, InstitucionId = inst });
        var w = new ReclutamientoWorker(sp.GetRequiredService<IServiceScopeFactory>(), new RelojFalso(), opc,
            new EntornoFalso(), NullLogger<ReclutamientoWorker>.Instance);
        return (w, c, p, s);
    }

    [Fact]
    public async Task Poll_procesa_cada_pendiente_con_la_institucion_configurada()
    {
        var (w, c, p, _) = Armar(true, 7);
        await w.PasarPendientesAsync(CancellationToken.None);
        Assert.Equal(1, c.LlamadasPendientes);
        Assert.Equal([("C-1", 7L), ("C-2", 7L)], p.Llamadas);
        Assert.Equal(7L, p.TenantVisto); // el tenant se fijo antes de resolver el servicio del scope
    }

    [Fact]
    public async Task Poll_un_error_en_un_elemento_no_detiene_a_los_demas()
    {
        var (w, _, p, _) = Armar(true, 7);
        p.FallaEn = "C-1";
        await w.PasarPendientesAsync(CancellationToken.None);
        Assert.Equal(2, p.Llamadas.Count);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 0)]
    public async Task Poll_deshabilitado_o_sin_institucion_no_hace_nada(bool habilitado, long inst)
    {
        var (w, c, p, _) = Armar(habilitado, inst);
        await w.PasarPendientesAsync(CancellationToken.None);
        Assert.Equal(0, c.LlamadasPendientes);
        Assert.Empty(p.Llamadas);
    }

    [Fact]
    public async Task Sync_nocturna_llama_al_sincronizador_una_vez()
    {
        var (w, _, _, s) = Armar(true, 7);
        await w.PasarSyncNocturnaAsync(CancellationToken.None);
        Assert.Equal(1, s.Llamadas);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, -1)]
    public async Task Sync_deshabilitada_o_sin_institucion_no_llama(bool habilitado, long inst)
    {
        var (w, _, _, s) = Armar(habilitado, inst);
        await w.PasarSyncNocturnaAsync(CancellationToken.None);
        Assert.Equal(0, s.Llamadas);
    }
}
