using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Pruebas.Integracion;
using static Gente360.Pruebas.Planillas.SemillaAumentoEscala;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 38 (§7.1, §9): salario base reconocido de un nombramiento a una fecha, servicio resuelto del alcance.</summary>
public class SalarioReconocidoLectorTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static Task<SalarioBase?> Base(SemillaAumentoEscala s, long inst, long nombramiento, DateOnly fecha) =>
        s.EnAlcance<ISalarioReconocido, SalarioBase?>(inst, x => x.BaseAsync(inst, nombramiento, fecha, default));

    [Fact]
    public async Task personal_actual_parte_de_la_escala_inicial()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        Assert.Equal(new SalarioBase(BaseC1, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.EscalaDePartida, m.Escala1, 1, A1, m.CategoriaC),
            await Base(s, m.Inst, m.P1.NombramientoId, A2));
        Assert.Equal(new SalarioBase(GlobalC1, EsquemaSalarial.Global, OrigenSalarioReconocido.EscalaDePartida, m.Escala1, 1, A1, m.CategoriaC),
            await Base(s, m.Inst, m.P4.NombramientoId, A2));
    }

    [Fact]
    public async Task antes_de_aplicar_devuelve_el_anterior()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        await s.AumentoC(m, m.P1); // fila viva, no aplicada
        var r = await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(10));
        Assert.Equal(BaseC1, r!.Monto);
        Assert.Equal(OrigenSalarioReconocido.EscalaDePartida, r.Origen);
    }

    [Fact]
    public async Task aplicada_rige_desde_su_fecha()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var anulada = await s.AumentoC(m, m.P1);
        await s.Anular(m, anulada.Fila);
        Assert.Equal(BaseC1, (await Base(s, m.Inst, m.P1.NombramientoId, A2))!.Monto); // anulada no cuenta

        var viva = await s.AumentoC(m, m.P1);
        await s.Aplicar(m, viva.Fila);
        Assert.Equal(BaseC1, (await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(-1)))!.Monto);
        Assert.Equal(new SalarioBase(BaseC2, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.Accion, m.Escala2, 2, A2, m.CategoriaC),
            await Base(s, m.Inst, m.P1.NombramientoId, A2));
    }

    [Fact]
    public async Task traslado_en_la_misma_categoria_no_cambia_el_reconocido()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var f = await s.AumentoC(m, m.P1);
        await s.Aplicar(m, f.Fila);
        var nuevo = await s.Trasladar(m, m.P1.Id, m.P1.NombramientoId, await s.Plaza(m, m.CategoriaC), A2.AddDays(30));
        var r = await Base(s, m.Inst, nuevo, A2.AddDays(40));
        Assert.Equal(BaseC2, r!.Monto);
        Assert.Equal(OrigenSalarioReconocido.Accion, r.Origen);
    }

    [Fact]
    public async Task cambio_de_categoria_parte_de_la_escala_vigente_a_su_inicio()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var f = await s.AumentoC(m, m.P1);
        await s.Aplicar(m, f.Fila);
        var nuevo = await s.Trasladar(m, m.P1.Id, m.P1.NombramientoId, await s.Plaza(m, m.CategoriaD), A2.AddDays(30));
        Assert.Equal(new SalarioBase(BaseD2, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.EscalaDePartida, m.Escala2, 2, A2.AddDays(30), m.CategoriaD),
            await Base(s, m.Inst, nuevo, A2.AddDays(40)));
    }

    [Fact]
    public async Task cambio_de_categoria_posterior_a_rige_conserva_el_tramo_ganado()
    {
        // Decision del usuario (2026-12-31): la fila aplicada cuenta en [rige_desde, dia del cambio); desde el cambio, la categoria nueva.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var f = await s.AumentoC(m, m.P1);
        await s.Aplicar(m, f.Fila);
        var cambio = A2.AddDays(30);
        var nuevo = await s.Trasladar(m, m.P1.Id, m.P1.NombramientoId, await s.Plaza(m, m.CategoriaD), cambio);

        Assert.Equal(new SalarioBase(BaseC2, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.Accion, m.Escala2, 2, A2, m.CategoriaC),
            await Base(s, m.Inst, m.P1.NombramientoId, A2));
        Assert.Equal(BaseC2, (await Base(s, m.Inst, m.P1.NombramientoId, cambio.AddDays(-1)))!.Monto);
        // Desde el cambio, el nombramiento viejo ya no da base (ni el aumento) y el nuevo parte de la escala de su categoria.
        Assert.Null(await Base(s, m.Inst, m.P1.NombramientoId, cambio));
        Assert.Null(await Base(s, m.Inst, m.P1.NombramientoId, cambio.AddDays(60)));
        Assert.Equal(new SalarioBase(BaseD2, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.EscalaDePartida, m.Escala2, 2, cambio, m.CategoriaD),
            await Base(s, m.Inst, nuevo, cambio));
    }

    [Fact]
    public async Task cese_despues_de_rige_corta_la_base_en_el_fin_del_nombramiento()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var f = await s.AumentoC(m, m.P1);
        await s.Aplicar(m, f.Fila);
        await s.Cerrar(m, m.P1.NombramientoId, A2.AddDays(30));
        Assert.Equal(BaseC2, (await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(29)))!.Monto);
        Assert.Null(await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(30)));
    }

    [Fact]
    public async Task quien_vuelve_a_la_categoria_ignora_la_fila_de_su_primera_permanencia()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var f = await s.AumentoC(m, m.P1); // aplicada en la primera permanencia en C (rige A2)
        await s.Aplicar(m, f.Fila);
        var enD = await s.Trasladar(m, m.P1.Id, m.P1.NombramientoId, await s.Plaza(m, m.CategoriaD), A2.AddDays(30));
        var regreso = await s.Trasladar(m, m.P1.Id, enD, await s.Plaza(m, m.CategoriaC), A2.AddDays(60));

        // rige_desde (A2) < inicio de la nueva permanencia (A2+60): la fila vieja no cuenta; parte de la escala vigente a su inicio.
        Assert.Equal(new SalarioBase(BaseC2, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.EscalaDePartida, m.Escala2, 2, A2.AddDays(60), m.CategoriaC),
            await Base(s, m.Inst, regreso, A2.AddDays(70)));
    }

    [Fact]
    public async Task dos_filas_aplicadas_gana_la_de_mayor_rige_desde_y_en_empate_la_de_mayor_id()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var escala3 = await s.EscalaNueva(m, 3, A2.AddDays(10), false, m.Escala2, aprobar: false, (m.CategoriaC, BaseC2, GlobalC2, 870000m, null));
        async Task<long> Fila(long escala, decimal nuevo, DateOnly rige)
        {
            var accion = await s.Accion(m, m.P1.Id);
            var id = await s.Reconocido(m, new FilaReconocida(accion, m.P1.Id, m.P1.NombramientoId, m.CategoriaC, escala, ResultadoAumento.Aumento,
                EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, BaseC1, nuevo, rige));
            await s.Aplicar(m, id);
            return id;
        }

        // Orden primario: rige_desde descendente, aunque la fila mas reciente (mayor id) rija antes.
        await Fila(m.Escala1, 860000m, A2.AddDays(10));
        await Fila(m.Escala2, BaseC2, A2);
        Assert.Equal(860000m, (await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(20)))!.Monto);
        Assert.Equal(BaseC2, (await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(5)))!.Monto);

        // Orden secundario: con el mismo rige_desde gana el mayor id (la ultima fila escrita).
        await Fila(escala3, 870000m, A2.AddDays(10));
        Assert.Equal(new SalarioBase(870000m, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.Accion, escala3, 3, A2.AddDays(10), m.CategoriaC),
            await Base(s, m.Inst, m.P1.NombramientoId, A2.AddDays(20)));
    }

    [Fact]
    public async Task ingreso_despues_de_la_fecha_de_aplicacion_cobra_la_escala_de_su_dia()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var p = await s.Persona(m, A2.AddDays(10), await s.Plaza(m, m.CategoriaC));
        Assert.Equal(new SalarioBase(BaseC2, EsquemaSalarial.Compuesto, OrigenSalarioReconocido.EscalaDePartida, m.Escala2, 2, A2.AddDays(10), m.CategoriaC),
            await Base(s, m.Inst, p.NombramientoId, A2.AddDays(10)));
        Assert.Null(await Base(s, m.Inst, p.NombramientoId, A2.AddDays(9)));
    }

    [Fact]
    public async Task sin_perfil_el_esquema_sale_del_tipo_de_la_linea()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var p = await s.Persona(m, Ingreso, await s.Plaza(m, m.CategoriaC), esquema: null);
        var r = await Base(s, m.Inst, p.NombramientoId, A2);
        Assert.Equal((BaseC1, EsquemaSalarial.Compuesto), (r!.Monto, r.Esquema));
    }

    [Fact]
    public async Task sin_plaza_o_sin_categoria_es_null()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var sinPlaza = await s.Persona(m, Ingreso, null);
        var sinCategoria = await s.Persona(m, Ingreso, await s.Plaza(m, null));
        Assert.Null(await Base(s, m.Inst, sinPlaza.NombramientoId, A2));
        Assert.Null(await Base(s, m.Inst, sinCategoria.NombramientoId, A2));
        Assert.Null(await Base(s, m.Inst, long.MaxValue, A2));
    }

    [Fact]
    public async Task otra_institucion_no_ve_nada()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var f = await s.AumentoC(m, m.P1);
        await s.Aplicar(m, f.Fila);
        var otra = await s.Crear();
        Assert.Null(await Base(s, otra.Inst, m.P1.NombramientoId, A2));
        // Aun pidiendo la institucion ajena con el alcance fijado en la propia, nada se filtra.
        Assert.Null(await s.EnAlcance<ISalarioReconocido, SalarioBase?>(otra.Inst, x => x.BaseAsync(m.Inst, m.P1.NombramientoId, A2, default)));
    }
}
