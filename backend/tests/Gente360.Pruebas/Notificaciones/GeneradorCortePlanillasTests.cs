using Gente360.Dominio.Comun;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Pruebas.Integracion;
using Gente360.Pruebas.Planillas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Notificaciones;

/// <summary>
/// Inc 33.2 Task 4: dos dias antes del corte de novedades de un periodo Abierto se avisa a quien calcula y a quien revisa planilla,
/// solo si hay pendientes (novedades propuestas o con error que rigen hasta el fin del periodo; esquemas, pluses, cuentas o creditos
/// por revisar). Reloj fijo. El aviso nunca habla de pagar ni lleva montos.
/// </summary>
public class GeneradorCortePlanillasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly SemillaInsumos _s = new(pg);
    private static readonly DateOnly Hoy = new(2091, 5, 10);

    private sealed class RelojFijo(DateOnly hoy) : IReloj { public DateOnly HoyCR() => hoy; }

    private async Task<int> Generar(long inst, DateOnly hoy)
    {
        var ctx = new ContextoPrueba { InstitucionId = inst };
        await using var db = pg.CrearContextoApp(ctx);
        await using var pl = pg.CrearPlanillasApp(ctx);
        var g = new GeneradorCortePlanillas(db, pl, new NotificacionRepositorio(db), new EntregaRepositorio(db), new ResolutorDestinatarios(db), new RelojFijo(hoy));
        return await g.GenerarAsync(inst, default);
    }

    private static async Task<List<Notificacion>> Avisos(SemillaInsumos.Entorno e)
    {
        await using var db = e.D.Admin();
        return await db.Notificaciones.AsNoTracking()
            .Where(n => n.InstitucionId == e.Inst && n.Tipo == GeneradorCortePlanillas.Tipo).ToListAsync();
    }

    [Fact]
    public async Task Avisa_dos_dias_antes_del_corte_solo_si_hay_pendientes()
    {
        var e = await _s.Institucion("gcp-avisa");
        var p = await _s.Persona(e);
        var periodo = await _s.PeriodoConCorte(e, Hoy.AddDays(2), 1);

        // sin pendientes: nada
        Assert.Equal(0, await Generar(e.Inst, Hoy));
        Assert.Empty(await Avisos(e));

        // una novedad propuesta del periodo: un dia antes o despues de los dos dias no avisa; a los dos dias si
        await _s.NovedadManualPropuesta(e, p.Id, Hoy);
        Assert.Equal(0, await Generar(e.Inst, Hoy.AddDays(-1)));
        Assert.Equal(0, await Generar(e.Inst, Hoy.AddDays(1)));
        Assert.True(await Generar(e.Inst, Hoy) > 0);

        var avisos = await Avisos(e);
        Assert.Contains(avisos, n => n.UsuarioId == e.Calc);
        Assert.Contains(avisos, n => n.UsuarioId == e.Rev);
        Assert.DoesNotContain(avisos, n => n.UsuarioId == e.Ver);
        Assert.All(avisos, n =>
        {
            Assert.Equal(("periodo_pago", periodo.ToString(), $"plcorte:{periodo}:{n.UsuarioId}"), (n.EntidadTipo, n.EntidadId, n.ClaveDedup));
            Assert.Contains("12/05/2091", n.Cuerpo);
            Assert.DoesNotContain("777333", n.Cuerpo);
            Assert.DoesNotContain("777.333", n.Cuerpo);
        });
    }

    [Fact]
    public async Task Insumos_por_revisar_o_novedad_con_error_tambien_son_pendientes()
    {
        async Task Caso(string cod, Func<SemillaInsumos.Entorno, long, Task> pendiente)
        {
            var e = await _s.Institucion(cod);
            var p = await _s.Persona(e, new SemillaInsumos.Opciones(ConCuenta: false, ConPerfil: false));
            await _s.PeriodoConCorte(e, Hoy.AddDays(2), 1);
            Assert.Equal(0, await Generar(e.Inst, Hoy));
            await pendiente(e, p.Id);
            Assert.True(await Generar(e.Inst, Hoy) > 0, cod);
        }

        await Caso("gcp-cuenta", (e, p) => _s.Cuenta(e, p, "Propuesto"));
        await Caso("gcp-perfil", (e, p) => _s.Perfil(e, p, "Compuesto", "Propuesto"));
        await Caso("gcp-credito", (e, p) => _s.Credito(e, p, "HIJO-1", "Propuesto"));
        await Caso("gcp-plus", async (e, p) => await _s.Componente(e, p, (await _s.Plus(e)).Plus, "Propuesto"));
        await Caso("gcp-error", (e, p) => _s.NovedadError(e, p, Hoy));
    }

    [Fact]
    public async Task No_avisa_dos_veces_el_mismo_periodo()
    {
        var e = await _s.Institucion("gcp-dedup");
        var p = await _s.Persona(e);
        await _s.PeriodoConCorte(e, Hoy.AddDays(2), 1);
        await _s.NovedadManualPropuesta(e, p.Id, Hoy);

        var primera = await Generar(e.Inst, Hoy);
        Assert.True(primera > 0);
        Assert.Equal(0, await Generar(e.Inst, Hoy));
        Assert.Equal(primera, (await Avisos(e)).Count);
    }

    [Fact]
    public async Task Sin_planillas_activo_no_avisa()
    {
        var e = await _s.Institucion("gcp-inactivo", planillas: false);
        var p = await _s.Persona(e);
        await _s.PeriodoConCorte(e, Hoy.AddDays(2), 1);
        await _s.NovedadManualPropuesta(e, p.Id, Hoy);

        Assert.Equal(0, await Generar(e.Inst, Hoy));
        Assert.Empty(await Avisos(e));
    }

    [Fact]
    public async Task Periodo_cerrado_no_avisa()
    {
        var e = await _s.Institucion("gcp-cerrado");
        var p = await _s.Persona(e);
        await _s.PeriodoConCorte(e, Hoy.AddDays(2), 1, "Cerrado");
        await _s.NovedadManualPropuesta(e, p.Id, Hoy);

        Assert.Equal(0, await Generar(e.Inst, Hoy));
        Assert.Empty(await Avisos(e));
    }

    [Fact]
    public async Task Aviso_no_dice_pagar()
    {
        var e = await _s.Institucion("gcp-pagar");
        var p = await _s.Persona(e);
        await _s.PeriodoConCorte(e, Hoy.AddDays(2), 1);
        await _s.NovedadManualPropuesta(e, p.Id, Hoy);
        await _s.Cuenta(e, p.Id, "Propuesto");

        Assert.True(await Generar(e.Inst, Hoy) > 0);
        var avisos = await Avisos(e);
        Assert.NotEmpty(avisos);
        Assert.All(avisos, n =>
        {
            Assert.DoesNotContain("pagar", n.Titulo, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pagar", n.Cuerpo, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("autoriz", n.Cuerpo, StringComparison.OrdinalIgnoreCase);
        });
        var espec = CatalogoTiposNotificacion.Para(GeneradorCortePlanillas.Tipo)!;
        Assert.Equal(SeveridadNotificacion.Aviso, espec.Severidad);
    }
}
