using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Organigrama;
using UnidadOrg = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Unidad.Organigrama;

/// <summary>Resolutor de cadena de aprobadores con fakes. Arbol: Raiz(1) -> Hijo(2) -> Nieto(3).</summary>
public class ResolutorCadenaTests
{
    private const long Inst = 10;
    private const long Raiz = 1, Hijo = 2, Nieto = 3;
    private const long JefeRaiz = 101, JefeHijo = 102, JefeNieto = 103, Suplente = 201, Solicitante = 300;
    private static readonly DateOnly Hoy = new(2026, 6, 15);

    private sealed class FakePersonas(Dictionary<long, long?> unidadPorPersona) : IPersonaRepositorio
    {
        public Task<Persona?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default) =>
            Task.FromResult<Persona?>(unidadPorPersona.TryGetValue(id, out var u) ? new Persona { Id = id, InstitucionId = Inst, UnidadId = u } : null);
        public Task<PaginaPersonas> BuscarAsync(long institucionId, FiltroPersonas filtro, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(ResultadoAlta Resultado, Persona? Persona)> AltaOReingresoAsync(long institucionId, long? usuarioId, Persona datos, DateOnly? fechaBaseAntiguedad, CancellationToken ct = default) => throw new NotImplementedException();
        public Task ActualizarContactoAsync(long institucionId, long personaId, string? correo, string? telefono, string? direccion, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task ActualizarDatosAsync(long institucionId, long personaId, Gente360.Dominio.Expediente.Actualizaciones.CambiosDatos cambios, long actorId, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class FakeCatalogo : ICatalogoRepositorio
    {
        public Task<IReadOnlyList<UnidadOrg>> ListarAsync(long inst, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<UnidadOrg>>(
            [
                new UnidadOrg { Id = Raiz, InstitucionId = Inst },
                new UnidadOrg { Id = Hijo, InstitucionId = Inst, PadreId = Raiz },
                new UnidadOrg { Id = Nieto, InstitucionId = Inst, PadreId = Hijo },
            ]);
        public Task<IReadOnlyList<UnidadOrg>?> DescendientesAsync(long unidadId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<string?> ValidarPadreAsync(long? unidadId, long? padreId, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class FakeJefaturas(Dictionary<long, long> jefePorUnidad) : IJefaturaUnidadRepositorio
    {
        public Task<JefaturaUnidad?> VigenteAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct) =>
            Task.FromResult<JefaturaUnidad?>(jefePorUnidad.TryGetValue(unidadId, out var p) ? new JefaturaUnidad { UnidadId = unidadId, PersonaId = p } : null);
        public Task<IReadOnlyList<JefaturaUnidad>> HistoriaAsync(long inst, long unidadId, CancellationToken ct) => throw new NotImplementedException();
        public Task<ResultadoJefatura> AsignarAsync(long inst, long usuarioId, long unidadId, long personaId, DateOnly desde, DateOnly? hasta, string? obs, CancellationToken ct) => throw new NotImplementedException();
        public Task<ResultadoCierreJefatura> CerrarAsync(long inst, long usuarioId, long id, DateOnly hasta, CancellationToken ct) => throw new NotImplementedException();
    }

    private sealed class FakeDelegaciones(params DelegacionAprobacion[] todas) : IDelegacionRepositorio
    {
        public Task<IReadOnlyList<DelegacionAprobacion>> VigentesDeDeleganteAsync(long inst, long deleganteId, DateOnly fecha, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DelegacionAprobacion>>(todas.Where(d => d.PersonaDeleganteId == deleganteId).ToList());
        public Task<IReadOnlyList<DelegacionAprobacion>> ListarAsync(long inst, long? personaId, CancellationToken ct) => throw new NotImplementedException();
        public Task<ResultadoDelegacion> CrearAsync(DelegacionAprobacion d, long usuarioId, CancellationToken ct) => throw new NotImplementedException();
        public Task<bool> EliminarAsync(long inst, long usuarioId, long id, CancellationToken ct) => throw new NotImplementedException();
    }

    private sealed class FakeDesignados(Dictionary<long, long[]> porUnidad) : IAprobadorVacacionesRepositorio
    {
        public Task<IReadOnlyList<AprobadorVacaciones>> ListarPorUnidadAsync(long inst, long unidadId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AprobadorVacaciones>>(porUnidad.TryGetValue(unidadId, out var ps)
                ? ps.Select(p => new AprobadorVacaciones { UnidadId = unidadId, PersonaId = p }).ToList() : []);
        public Task<IReadOnlySet<long>> UnidadesDePersonaAsync(long inst, long personaId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<long> AgregarAsync(AprobadorVacaciones a, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task EliminarAsync(long inst, long id, long usuarioId, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private static ResolutorCadenaAprobacion Crear(Dictionary<long, long> jefes, long unidadSolicitante = Nieto,
        Dictionary<long, long[]>? designados = null, params DelegacionAprobacion[] delegaciones) =>
        new(new FakePersonas(new() { [Solicitante] = unidadSolicitante, [JefeNieto] = Nieto }), new FakeCatalogo(),
            new FakeJefaturas(jefes), new FakeDelegaciones(delegaciones), new FakeDesignados(designados ?? []));

    private static readonly Dictionary<long, long> TresJefes = new() { [Raiz] = JefeRaiz, [Hijo] = JefeHijo, [Nieto] = JefeNieto };

    [Fact]
    public async Task La_cadena_sube_por_los_ancestros_en_orden()
    {
        var c = await Crear(TresJefes).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.False(c.TieneHuecos);
        Assert.Equal([JefeNieto, JefeHijo, JefeRaiz], c.Pasos.Select(p => p.PersonaEfectivaId!.Value));
        Assert.Equal([1, 2, 3], c.Pasos.Select(p => p.Orden));
        Assert.Equal([Nieto, Hijo, Raiz], c.Pasos.Select(p => p.UnidadId!.Value));
        Assert.All(c.Pasos, p => { Assert.Equal("Jefatura", p.Rol); Assert.False(p.EsSuplente); Assert.Equal(p.PersonaTitularId, p.PersonaEfectivaId); });
    }

    [Fact]
    public async Task Los_designados_de_la_unidad_se_agregan_como_pasos_Designado()
    {
        var c = await Crear(TresJefes, designados: new() { [Hijo] = [777] }).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.Equal([JefeNieto, JefeHijo, 777, JefeRaiz], c.Pasos.Select(p => p.PersonaEfectivaId!.Value));
        Assert.Equal("Designado", c.Pasos[2].Rol);
    }

    [Fact]
    public async Task Titular_con_delegacion_aplicable_queda_suplido()
    {
        var d = new DelegacionAprobacion { PersonaDeleganteId = JefeHijo, PersonaSuplenteId = Suplente, Alcance = AlcanceDelegacion.PorTramite, TipoTramite = "VACACIONES", Motivo = MotivoDelegacion.Vacaciones };
        var c = await Crear(TresJefes, delegaciones: d).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        var paso = c.Pasos.Single(p => p.UnidadId == Hijo);
        Assert.True(paso.EsSuplente);
        Assert.Equal(Suplente, paso.PersonaEfectivaId);
        Assert.Equal(JefeHijo, paso.PersonaTitularId);
        Assert.NotNull(paso.Nota);
        Assert.False(c.Pasos.Where(p => p.UnidadId != Hijo).Any(p => p.EsSuplente));
    }

    [Fact]
    public async Task Delegacion_de_otro_tramite_no_aplica_y_Todos_si()
    {
        var otro = new DelegacionAprobacion { PersonaDeleganteId = JefeHijo, PersonaSuplenteId = Suplente, Alcance = AlcanceDelegacion.PorTramite, TipoTramite = "permisos" };
        var todos = new DelegacionAprobacion { PersonaDeleganteId = JefeRaiz, PersonaSuplenteId = Suplente, Alcance = AlcanceDelegacion.Todos };
        var c = await Crear(TresJefes, delegaciones: [otro, todos]).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.False(c.Pasos.Single(p => p.UnidadId == Hijo).EsSuplente);
        Assert.True(c.Pasos.Single(p => p.UnidadId == Raiz).EsSuplente);
    }

    [Fact]
    public async Task Un_paso_que_resuelve_al_solicitante_se_salta_y_se_registra()
    {
        // El solicitante es el jefe de su propia unidad (Nieto): no puede aprobarse a si mismo.
        var jefes = new Dictionary<long, long> { [Raiz] = JefeRaiz, [Hijo] = JefeHijo, [Nieto] = Solicitante };
        var c = await Crear(jefes).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.DoesNotContain(c.Pasos, p => p.PersonaTitularId == Solicitante || p.PersonaEfectivaId == Solicitante);
        Assert.Equal([JefeHijo, JefeRaiz], c.Pasos.Select(p => p.PersonaEfectivaId!.Value));
        Assert.Contains("propio solicitante", c.Pasos[0].Nota);
        Assert.False(c.TieneHuecos);
    }

    [Fact]
    public async Task Suplente_que_es_el_solicitante_tambien_se_salta()
    {
        var d = new DelegacionAprobacion { PersonaDeleganteId = JefeNieto, PersonaSuplenteId = Solicitante, Alcance = AlcanceDelegacion.Todos };
        var c = await Crear(TresJefes, delegaciones: d).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.DoesNotContain(c.Pasos, p => p.PersonaEfectivaId == Solicitante);
        Assert.Equal([JefeHijo, JefeRaiz], c.Pasos.Select(p => p.PersonaEfectivaId!.Value));
    }

    [Fact]
    public async Task Si_solo_queda_el_solicitante_la_cadena_no_es_vacia_sino_hueco()
    {
        var c = await Crear(new() { [Nieto] = Solicitante }).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.True(c.TieneHuecos);
        Assert.NotEmpty(c.Pasos);
        Assert.DoesNotContain(c.Pasos, p => p.PersonaEfectivaId == Solicitante);
    }

    [Fact]
    public async Task Unidad_sin_jefatura_vigente_es_paso_SinAprobador_con_huecos()
    {
        var c = await Crear(new() { [Raiz] = JefeRaiz, [Nieto] = JefeNieto }).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);

        Assert.True(c.TieneHuecos);
        var hueco = c.Pasos.Single(p => p.Rol == "SinAprobador");
        Assert.Equal(Hijo, hueco.UnidadId);
        Assert.Null(hueco.PersonaEfectivaId);
        Assert.Equal([JefeNieto, JefeRaiz], c.Pasos.Where(p => p.Rol != "SinAprobador").Select(p => p.PersonaEfectivaId!.Value));
    }

    [Fact]
    public async Task Solicitante_sin_unidad_o_inexistente_es_hueco()
    {
        var sinUnidad = await Crear(TresJefes, unidadSolicitante: 0).ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);
        // unidad 0 no existe en el arbol: tambien hueco
        Assert.True(sinUnidad.TieneHuecos);

        var r = new ResolutorCadenaAprobacion(new FakePersonas(new() { [Solicitante] = null }), new FakeCatalogo(),
            new FakeJefaturas(TresJefes), new FakeDelegaciones(), new FakeDesignados([]));
        var c = await r.ResolverAsync(Inst, "vacaciones", Solicitante, Hoy, default);
        Assert.True(c.TieneHuecos);
        Assert.Equal("SinAprobador", Assert.Single(c.Pasos).Rol);
    }
}
