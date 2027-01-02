using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.Motor;
using Gente360.Pruebas.Integracion;
using Gente360.Pruebas.Unidad.Planillas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 35 Task 6: parametros del periodo (base propia: los parametros nacionales son globales).</summary>
public class LectorParametrosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly SemillaInsumos _s = new(pg);

    private async Task<T> Con<T>(long inst, Func<IServiceProvider, Task<T>> uso)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        using var scope = fabrica.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return await uso(scope.ServiceProvider);
    }

    private Task<PeriodoPago> PeriodoMarzo(SemillaInsumos.Entorno e) =>
        Task.FromResult(new PeriodoPago { InstitucionId = e.Inst, Anio = 2027, Numero = 3, Frecuencia = FrecuenciaPago.Mensual, Desde = new DateOnly(2027, 3, 1), Hasta = new DateOnly(2027, 3, 31) });

    [Fact]
    public async Task Parametros_solo_aprobados()
    {
        var e = await _s.Institucion("arm-param");
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn);
            await c0.ExecuteNonQueryAsync();
            await using var c1 = new NpgsqlCommand(@"INSERT INTO planilla.parametro_nacional (codigo, tipo, valor, vigente_desde, norma, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                VALUES ('MINIMO_INEMBARGABLE', 'Monto', '{""monto"": ""284730.00""}', '2027-01-01', 'x', 'Propuesto', @u, now(), NULL, NULL),
                       ('SEM_OBRERO', 'Tasa', '{""tasa"": ""0.0550""}', '2027-01-01', 'x', 'Aprobado', @u, now(), @r, now()),
                       ('PENSION_TOPE', 'Tasa', '{""tasa"": ""0.50""}', '2027-01-01', 'x', 'Propuesto', @u, now(), NULL, NULL)", cn);
            c1.Parameters.AddWithValue("u", e.Calc); c1.Parameters.AddWithValue("r", e.Rev);
            await c1.ExecuteNonQueryAsync();
        }
        var per = await PeriodoMarzo(e);

        var p = await Con(e.Inst, sp => sp.GetRequiredService<LectorParametrosPeriodo>().LeerAsync(e.Inst, per, default));
        Assert.Null(p.MinimoInembargable);
        Assert.Null(p.LimitesRebajo);
        Assert.Equal(0.0550m, p.Tasas["SEM_OBRERO"]);
        Assert.Single(p.Tasas);
        Assert.Null(p.Renta);
    }
}
