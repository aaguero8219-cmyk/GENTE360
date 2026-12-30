using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Reclutamiento;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

public class SincronizadorReclutamientoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 22);

    private sealed class RelojFijo : IReloj { public DateOnly HoyCR() => Hoy; }

    private sealed class ClienteFalso : IClienteReclutamiento
    {
        public List<string> Llamadas { get; } = [];
        public List<PlazaRs> Plazas { get; } = [];
        public Exception? FallaEnPlazas { get; init; }
        public Exception? FallaEnUnidades { get; init; }

        public Task<EstadoRs> EstadoAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> unidades, bool todoONada, CancellationToken ct)
        {
            Llamadas.Add("unidades");
            if (FallaEnUnidades is not null) throw FallaEnUnidades;
            return Task.FromResult(new ResultadoPut(true, unidades.Count, 0, []));
        }

        public Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> plazas, bool todoONada, CancellationToken ct)
        {
            Llamadas.Add("plazas");
            if (FallaEnPlazas is not null) throw FallaEnPlazas;
            Plazas.AddRange(plazas);
            return Task.FromResult(new ResultadoPut(true, plazas.Count, 0, []));
        }

        public Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? desde, CancellationToken ct) => throw new NotSupportedException();
        public Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, CancellationToken ct) => throw new NotSupportedException();
        public Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string urlRelativa, CancellationToken ct) => throw new NotSupportedException();
        public Task ConfirmarIngresoAsync(string concurso, IngresoRs ingreso, CancellationToken ct) => throw new NotSupportedException();
    }

    private async Task<long> Sembrar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var unidad = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "TI", Nombre = "Tecnolog\u00eda" };
        db.Unidades.Add(unidad);
        await db.SaveChangesAsync();

        Plaza P(string num, EstadoPlaza e = EstadoPlaza.Activa) => new()
        {
            InstitucionId = inst, Numero = num, Clase = "Profesional 1", Jornada = "TC", UnidadId = unidad.Id,
            Estado = e, FechaCreacion = DateTimeOffset.UtcNow
        };
        var vacante = P("P-VAC"); var ocupada = P("P-OCU"); var borde = P("P-BOR");
        db.Plazas.AddRange(vacante, ocupada, borde);
        await db.SaveChangesAsync();

        Persona Pe(string ced, string nombre) => new()
        {
            InstitucionId = inst, NumeroIdentificacion = ced, Nombre = nombre, PrimerApellido = "Mora", SegundoApellido = "Solano",
            Estado = EstadoPersona.Activo, FechaIngreso = Hoy.AddYears(-3), FechaBaseAntiguedad = Hoy.AddYears(-3),
            FechaCreacion = DateTimeOffset.UtcNow
        };
        var ana = Pe(codigo + "-1", "Ana"); var beto = Pe(codigo + "-2", "Beto");
        db.Personas.AddRange(ana, beto);
        await db.SaveChangesAsync();

        Nombramiento N(Persona p, Plaza pl, DateOnly desde, DateOnly? hasta) => new()
        {
            InstitucionId = inst, PersonaId = p.Id, PlazaId = pl.Id, Puesto = "Analista", Clase = "Profesional 1", Jornada = "TC",
            UnidadId = unidad.Id, Condicion = Condicion.Propiedad, VigenciaDesde = desde, VigenciaHasta = hasta,
            FechaCreacion = DateTimeOffset.UtcNow
        };
        db.Nombramientos.Add(N(ana, ocupada, Hoy.AddYears(-1), null));
        db.Nombramientos.Add(N(beto, borde, Hoy.AddYears(-1), Hoy)); // VigenciaHasta == hoy: ya no vigente
        await db.SaveChangesAsync();
        return inst;
    }

    private async Task<(ResultadoSync r, ClienteFalso c)> Ejecutar(long inst, ClienteFalso c)
    {
        var sp = new ServiceCollection().AddSingleton<IClienteReclutamiento>(c).BuildServiceProvider();
        var ctx = new ContextoInstitucionPeticion();
        ctx.Establecer(inst);
        await using var db = pg.CrearContextoApp(ctx);
        var r = await new SincronizadorReclutamiento(db, ctx, new RelojFijo(), sp).SincronizarTodoAsync(default);
        return (r, c);
    }

    [Fact]
    public async Task Envia_unidades_antes_que_plazas_y_deriva_ocupacion()
    {
        var inst = await Sembrar("sync-ok");
        var (r, c) = await Ejecutar(inst, new ClienteFalso());

        Assert.Equal(["unidades", "plazas"], c.Llamadas);
        Assert.Null(r.Error);
        Assert.Equal(1, r.Unidades);
        Assert.Equal(3, r.Plazas);
        Assert.Equal("Vacante", c.Plazas.Single(p => p.Codigo == "P-VAC").Estado);
        var ocu = c.Plazas.Single(p => p.Codigo == "P-OCU");
        Assert.Equal("Ocupada", ocu.Estado);
        Assert.Equal("Ana Mora Solano", ocu.Ocupante);
        Assert.Equal("TI", ocu.Unidad);
        // Borde: VigenciaHasta == hoy no es vigente.
        Assert.Equal("Vacante", c.Plazas.Single(p => p.Codigo == "P-BOR").Estado);
    }

    [Fact]
    public async Task Con_ordinario_y_sustituto_envia_al_ordinario()
    {
        var inst = await Sembrar("sync-sus");
        await using (var db = new DatosTenant(pg).Admin())
        {
            // Inc 30: propietario ausente (Ana) cubierto por un sustituto MAS RECIENTE (Carla) en la misma plaza.
            var ocupada = db.Plazas.Single(p => p.InstitucionId == inst && p.Numero == "P-OCU");
            var ana = db.Nombramientos.Single(n => n.InstitucionId == inst && n.PlazaId == ocupada.Id);
            var carla = new Persona
            {
                InstitucionId = inst, NumeroIdentificacion = "sync-sus-3", Nombre = "Carla", PrimerApellido = "Rojas",
                Estado = EstadoPersona.Activo, FechaIngreso = Hoy.AddYears(-1), FechaBaseAntiguedad = Hoy.AddYears(-1),
                FechaCreacion = DateTimeOffset.UtcNow
            };
            db.Personas.Add(carla);
            await db.SaveChangesAsync();
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = carla.Id, PlazaId = ocupada.Id, Puesto = ana.Puesto, Clase = ana.Clase, Jornada = ana.Jornada,
                UnidadId = ana.UnidadId, Condicion = Condicion.Interino, VigenciaDesde = Hoy.AddMonths(-1), EsSustitucion = true,
                FechaCreacion = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var (r, c) = await Ejecutar(inst, new ClienteFalso());

        Assert.Null(r.Error);
        var ocu = c.Plazas.Single(p => p.Codigo == "P-OCU");
        Assert.Equal("Ocupada", ocu.Estado);
        Assert.Equal("Ana Mora Solano", ocu.Ocupante);
    }

    [Fact]
    public async Task Error_de_RS_no_lanza_y_llena_Error_con_conteos_parciales()
    {
        var inst = await Sembrar("sync-err");
        var (r, _) = await Ejecutar(inst, new ClienteFalso
        {
            FallaEnPlazas = new ErrorReclutamientoException(422, "invalido", [new RechazoRs(0, "P-VAC", "unidad")])
        });
        Assert.NotNull(r.Error);
        Assert.Equal(1, r.Unidades);
        Assert.Equal(0, r.Plazas);
        Assert.Single(r.Rechazados);
    }

    [Fact]
    public async Task Fallo_de_red_no_lanza_y_llena_Error()
    {
        var inst = await Sembrar("sync-net");
        var (r, _) = await Ejecutar(inst, new ClienteFalso { FallaEnPlazas = new HttpRequestException("sin ruta") });
        Assert.NotNull(r.Error);
        Assert.DoesNotContain("sin ruta", r.Error); // el detalle va al log, no al cliente
        Assert.Equal(1, r.Unidades);
    }
}
