using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Pruebas.Integracion;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>Resolucion del aprobador efectivo del Manual de Puestos (RQ 08-01): configurado, o jefatura directa si esta inactivo / es el redactor.</summary>
public class ResolutorAprobadorManualTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 6, 15);

    /// <summary>Cadena falsa: la jefatura directa del aprobador (si hay) como unico paso.</summary>
    private sealed class FakeCadena(long? jefe) : IResolutorCadenaAprobacion
    {
        public Task<CadenaAprobacionResuelta> ResolverAsync(long inst, string tramite, long solicitanteId, DateOnly fecha, CancellationToken ct) =>
            Task.FromResult(new CadenaAprobacionResuelta(tramite, solicitanteId, fecha,
                jefe is { } j ? [new PasoCadenaResuelto(1, 1, "Jefatura", j, j, false, null)]
                    : [new PasoCadenaResuelto(1, 1, "SinAprobador", null, null, false, "hueco")], jefe is null));
    }

    private async Task<long> Persona(DatosTenant d, long inst, string cedula, EstadoPersona estado = EstadoPersona.Activo)
    {
        await using var db = d.Admin();
        var p = new Persona { InstitucionId = inst, NumeroIdentificacion = cedula, Nombre = cedula, PrimerApellido = "X", Estado = estado, FechaIngreso = Hoy, FechaBaseAntiguedad = Hoy };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<(ResolutorAprobadorManual r, long inst, long aprobador, long jefe, long redactor)> Escenario(string codigo, EstadoPersona estadoAprobador, long? jefeId, bool conJefe = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var aprobador = await Persona(d, inst, codigo + "-a", estadoAprobador);
        var jefe = await Persona(d, inst, codigo + "-j");
        var redactor = await Persona(d, inst, codigo + "-r");
        await using (var db = d.Admin())
        {
            db.ParametrosManualPuestos.Add(new ParametrosManualPuestos { InstitucionId = inst, PersonaAprobadoraId = aprobador });
            await db.SaveChangesAsync();
        }
        var ctx = d.Admin();
        return (new ResolutorAprobadorManual(ctx, new FakeCadena(conJefe ? jefe : null)), inst, aprobador, jefe, redactor);
    }

    [Fact]
    public async Task Aprobador_activo_y_distinto_del_redactor_es_el_configurado()
    {
        var (r, inst, aprobador, _, redactor) = await Escenario("ram-a", EstadoPersona.Activo, null);
        Assert.Equal(aprobador, await r.ResolverAsync(inst, redactor, Hoy, default));
    }

    [Fact]
    public async Task Aprobador_inactivo_cae_a_la_jefatura_directa()
    {
        var (r, inst, _, jefe, redactor) = await Escenario("ram-b", EstadoPersona.Pasivo, null);
        Assert.Equal(jefe, await r.ResolverAsync(inst, redactor, Hoy, default));
    }

    [Fact]
    public async Task Aprobador_igual_al_redactor_cae_a_la_jefatura_directa()
    {
        var (r, inst, aprobador, jefe, _) = await Escenario("ram-c", EstadoPersona.Activo, null);
        Assert.Equal(jefe, await r.ResolverAsync(inst, aprobador, Hoy, default));
    }

    [Fact]
    public async Task Sin_jefatura_devuelve_null()
    {
        var (r, inst, aprobador, _, _) = await Escenario("ram-d", EstadoPersona.Activo, null, conJefe: false);
        Assert.Null(await r.ResolverAsync(inst, aprobador, Hoy, default));
    }

    [Fact]
    public async Task Sin_parametros_configurados_devuelve_null()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ram-e");
        var r = new ResolutorAprobadorManual(d.Admin(), new FakeCadena(1));
        Assert.Null(await r.ResolverAsync(inst, null, Hoy, default));
    }

    [Fact]
    public async Task La_jefatura_que_es_el_redactor_se_descarta()
    {
        var (r, inst, _, jefe, _) = await Escenario("ram-f", EstadoPersona.Pasivo, null);
        Assert.Null(await r.ResolverAsync(inst, jefe, Hoy, default));
    }
}
