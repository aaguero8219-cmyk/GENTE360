using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Seguridad;
using UnidadOrg = Gente360.Dominio.Catalogos.Unidad; // el segmento de namespace "Unidad" ocultaria el tipo

namespace Gente360.Pruebas.Unidad.Seguridad;

/// <summary>
/// Motor de aprobacion jerarquica compartido, con fakes en memoria. Arbol: Raiz(1) -> Hijo(2) -> Nieto(3).
/// Cubre: designado directo, designado en ancestro, direccion inversa (descendiente NO aprueba al ancestro),
/// respaldo central (permiso + poblacion) y la expansion de unidades aprobables (designadas union descendientes).
/// </summary>
public class ServicioAprobacionJerarquicaTests
{
    private const long Inst = 10;
    private const long Raiz = 1, Hijo = 2, Nieto = 3;

    private static readonly IReadOnlyList<UnidadOrg> Arbol =
    [
        new UnidadOrg { Id = Raiz, InstitucionId = Inst, PadreId = null },
        new UnidadOrg { Id = Hijo, InstitucionId = Inst, PadreId = Raiz },
        new UnidadOrg { Id = Nieto, InstitucionId = Inst, PadreId = Hijo },
    ];

    private sealed class FakeAprobadores(IReadOnlySet<long> unidadesDelActor) : IAprobadorVacacionesRepositorio
    {
        public Task<IReadOnlySet<long>> UnidadesDePersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
            Task.FromResult(unidadesDelActor);
        public Task<IReadOnlyList<AprobadorVacaciones>> ListarPorUnidadAsync(long inst, long unidadId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<long> AgregarAsync(AprobadorVacaciones a, long usuarioId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task EliminarAsync(long inst, long id, long usuarioId, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class FakeCatalogo(IReadOnlyList<UnidadOrg> unidades) : ICatalogoRepositorio
    {
        // Devuelve copias frescas: el servicio enlaza Padre/Hijos en memoria y no debe contaminar la semilla compartida.
        public Task<IReadOnlyList<UnidadOrg>> ListarAsync(long inst, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<UnidadOrg>>(unidades.Select(u => new UnidadOrg
            { Id = u.Id, InstitucionId = u.InstitucionId, PadreId = u.PadreId }).ToList());
        public Task<IReadOnlyList<UnidadOrg>?> DescendientesAsync(long unidadId, CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<string?> ValidarPadreAsync(long? unidadId, long? padreId, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class FakeAutorizacion(bool puede) : IAutorizacion
    {
        public bool Puede(Usuario usuario, string recurso, string accion, long? institucionId = null) => puede;
    }

    private sealed class FakeAlcance(AlcanceVisible alcance) : IAlcancePoblacion
    {
        public Task<AlcanceVisible> ResolverAsync(Usuario actor, long institucionId, CancellationToken ct = default) =>
            Task.FromResult(alcance);
    }

    private static ServicioAprobacionJerarquica Servicio(
        IReadOnlySet<long> unidadesDelActor, bool permisoCentral = false, AlcanceVisible? alcance = null) =>
        new(new FakeAprobadores(unidadesDelActor), new FakeCatalogo(Arbol),
            new FakeAutorizacion(permisoCentral), new FakeAlcance(alcance ?? AlcanceVisible.Vacio));

    private static Usuario Actor(long personaId = 100) => new() { Id = 1, InstitucionId = Inst, PersonaId = personaId };
    private static Persona PersonaEn(long? unidadId) => new() { Id = 200, InstitucionId = Inst, UnidadId = unidadId };

    [Fact] // (a) designado directo aprueba su propia unidad
    public async Task Designado_directo_es_elegible_para_su_unidad()
    {
        var s = Servicio(new HashSet<long> { Hijo });
        Assert.True(await s.EsElegibleAsync(Actor(), Inst, PersonaEn(Hijo), "vacaciones", default));
    }

    [Fact] // (b) designado en un ancestro aprueba a una persona de la unidad descendiente
    public async Task Designado_en_ancestro_es_elegible_para_persona_de_unidad_descendiente()
    {
        var s = Servicio(new HashSet<long> { Raiz });
        Assert.True(await s.EsElegibleAsync(Actor(), Inst, PersonaEn(Nieto), "vacaciones", default));
    }

    [Fact] // (c) DIRECCION INVERSA: designado en un descendiente NO es elegible para persona de la unidad ancestra
    public async Task Designado_en_descendiente_no_es_elegible_para_persona_de_unidad_ancestra()
    {
        var s = Servicio(new HashSet<long> { Nieto }); // actor designado en el Nieto
        // persona en la Raiz (ancestra del Nieto): NO elegible (si se intercambiaran Ancestros/Descendientes, seria true)
        Assert.False(await s.EsElegibleAsync(Actor(), Inst, PersonaEn(Raiz), "vacaciones", default));
        // persona en el Hijo (tambien ancestro del Nieto): tampoco
        Assert.False(await s.EsElegibleAsync(Actor(), Inst, PersonaEn(Hijo), "vacaciones", default));
        // control positivo: su propia unidad (el Nieto) si
        Assert.True(await s.EsElegibleAsync(Actor(), Inst, PersonaEn(Nieto), "vacaciones", default));
    }

    [Fact] // (d) respaldo central: elegible solo con permiso Y poblacion
    public async Task Respaldo_central_requiere_permiso_y_poblacion()
    {
        var persona = PersonaEn(Hijo);
        // Sin designaciones. Con permiso ("permisos","aprobar") y la unidad en el alcance -> elegible.
        var conPoblacion = Servicio(new HashSet<long>(), permisoCentral: true, alcance: new AlcanceVisible(new HashSet<long> { Hijo }));
        Assert.True(await conPoblacion.EsElegibleAsync(Actor(), Inst, persona, "permisos", default));

        // Con permiso pero SIN poblacion (alcance vacio) -> NO elegible.
        var sinPoblacion = Servicio(new HashSet<long>(), permisoCentral: true, alcance: AlcanceVisible.Vacio);
        Assert.False(await sinPoblacion.EsElegibleAsync(Actor(), Inst, persona, "permisos", default));

        // Con poblacion pero SIN permiso -> NO elegible.
        var sinPermiso = Servicio(new HashSet<long>(), permisoCentral: false, alcance: new AlcanceVisible(new HashSet<long> { Hijo }));
        Assert.False(await sinPermiso.EsElegibleAsync(Actor(), Inst, persona, "permisos", default));
    }

    [Fact] // respaldo central con alcance TOTAL cubre cualquier persona
    public async Task Respaldo_central_con_alcance_total_es_elegible()
    {
        var s = Servicio(new HashSet<long>(), permisoCentral: true, alcance: AlcanceVisible.Total);
        Assert.True(await s.EsElegibleAsync(Actor(), Inst, PersonaEn(Nieto), "permisos", default));
    }

    [Fact] // actor sin persona ligada no tiene designaciones; sin permiso central -> no elegible
    public async Task Actor_sin_persona_ni_permiso_no_es_elegible()
    {
        var s = Servicio(new HashSet<long> { Raiz }); // aunque el fake devuelva unidades, el actor sin PersonaId no las consulta
        var actorSinPersona = new Usuario { Id = 1, InstitucionId = Inst, PersonaId = null };
        Assert.False(await s.EsElegibleAsync(actorSinPersona, Inst, PersonaEn(Hijo), "vacaciones", default));
    }

    [Fact] // (e) UnidadesAprobablesAsync = designadas union descendientes
    public async Task UnidadesAprobables_son_designadas_union_descendientes()
    {
        var s = Servicio(new HashSet<long> { Hijo }); // designado en el Hijo
        var r = await s.UnidadesAprobablesAsync(Actor(), Inst, default);
        Assert.Equal(new HashSet<long> { Hijo, Nieto }, r.ToHashSet()); // el Hijo y su descendiente Nieto
        Assert.DoesNotContain(Raiz, r); // nunca sube al ancestro
    }

    [Fact]
    public async Task UnidadesAprobables_vacio_sin_designaciones()
    {
        var s = Servicio(new HashSet<long>());
        Assert.Empty(await s.UnidadesAprobablesAsync(Actor(), Inst, default));
    }
}
