using Gente360.Dominio.Planillas.Escala;

namespace Gente360.Pruebas.Unidad;

/// <summary>Inc 38 (7.1): inicio de la permanencia de una persona en la categoria de un nombramiento.</summary>
public sealed class PermanenciaCategoriaTests
{
    private static readonly DateOnly Ingreso = new(2020, 1, 1);
    private static readonly DateOnly Corte = new(2027, 8, 1);

    [Fact]
    public void traslado_contiguo_en_la_misma_categoria_conserva_el_inicio()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, 10), new TramoNombramiento(2, Corte, null, 10) };
        Assert.Equal(Ingreso, PermanenciaCategoria.Inicio(tramos, 2));
    }

    [Fact]
    public void cambio_de_categoria_reinicia()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, 10), new TramoNombramiento(2, Corte, null, 20) };
        Assert.Equal(Corte, PermanenciaCategoria.Inicio(tramos, 2));
        Assert.Equal(Ingreso, PermanenciaCategoria.Inicio(tramos, 1));
    }

    [Fact]
    public void un_dia_de_hueco_reinicia()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, 10), new TramoNombramiento(2, Corte.AddDays(1), null, 10) };
        Assert.Equal(Corte.AddDays(1), PermanenciaCategoria.Inicio(tramos, 2));
    }

    [Fact]
    public void prorroga_contigua_conserva_y_la_cadena_se_recorre_entera()
    {
        var tramos = new[]
        {
            new TramoNombramiento(1, Ingreso, new DateOnly(2024, 1, 1), 10),
            new TramoNombramiento(2, new DateOnly(2024, 1, 1), Corte, 10),
            new TramoNombramiento(3, Corte, null, 10),
        };
        Assert.Equal(Ingreso, PermanenciaCategoria.Inicio(tramos, 3));
    }

    [Fact]
    public void con_dos_candidatos_contiguos_gana_el_de_mayor_id()
    {
        // 6 y 7 terminan el dia en que empieza 8; gana 7 (mayor id), que a su vez continua a 5.
        var tramos = new[]
        {
            new TramoNombramiento(5, Ingreso, new DateOnly(2024, 1, 1), 10),
            new TramoNombramiento(6, new DateOnly(2025, 1, 1), Corte, 10),
            new TramoNombramiento(7, new DateOnly(2024, 1, 1), Corte, 10),
            new TramoNombramiento(8, Corte, null, 10),
        };
        Assert.Equal(Ingreso, PermanenciaCategoria.Inicio(tramos, 8));
    }

    [Fact]
    public void nombramiento_sin_categoria_es_null()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, null, null) };
        Assert.Null(PermanenciaCategoria.Inicio(tramos, 1));
    }

    [Fact]
    public void id_ausente_es_null()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, null, 10) };
        Assert.Null(PermanenciaCategoria.Inicio(tramos, 99));
    }

    [Fact]
    public void un_tramo_sin_categoria_en_medio_corta_la_cadena()
    {
        var tramos = new[]
        {
            new TramoNombramiento(1, Ingreso, new DateOnly(2024, 1, 1), 10),
            new TramoNombramiento(2, new DateOnly(2024, 1, 1), Corte, null),
            new TramoNombramiento(3, Corte, null, 10),
        };
        Assert.Equal(Corte, PermanenciaCategoria.Inicio(tramos, 3));
    }

    // ----- Fin de la permanencia (decision del usuario 2026-12-31: se conserva el tramo ganado) -----

    [Fact]
    public void fin_de_la_permanencia_es_el_cambio_de_categoria()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, 10), new TramoNombramiento(2, Corte, null, 20) };
        Assert.Equal(Corte, PermanenciaCategoria.Fin(tramos, 1));
        Assert.Null(PermanenciaCategoria.Fin(tramos, 2));
    }

    [Fact]
    public void fin_recorre_traslados_y_prorrogas_en_la_misma_categoria()
    {
        var tramos = new[]
        {
            new TramoNombramiento(1, Ingreso, new DateOnly(2024, 1, 1), 10),
            new TramoNombramiento(2, new DateOnly(2024, 1, 1), Corte, 10),
            new TramoNombramiento(3, Corte, null, 10),
        };
        Assert.Null(PermanenciaCategoria.Fin(tramos, 1));
        var conAscenso = tramos.Select(t => t.Id == 3 ? t with { Hasta = Corte.AddDays(30) } : t)
            .Append(new TramoNombramiento(4, Corte.AddDays(30), null, 20)).ToArray();
        Assert.Equal(Corte.AddDays(30), PermanenciaCategoria.Fin(conAscenso, 1));
    }

    [Fact]
    public void fin_de_id_ausente_o_sin_categoria_es_null()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, null), new TramoNombramiento(2, Corte, null, 10) };
        Assert.Null(PermanenciaCategoria.Fin(tramos, 99));
        Assert.Null(PermanenciaCategoria.Fin(tramos, 1));
    }

    [Fact]
    public void fin_del_ultimo_nombramiento_con_hasta_y_sin_sucesor_es_su_hasta()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, 10) };
        Assert.Equal(Corte, PermanenciaCategoria.Fin(tramos, 1));
    }

    [Fact]
    public void fin_con_salida_y_regreso_a_la_categoria_corta_cada_permanencia()
    {
        // X -> Y -> X: la primera permanencia en X termina al pasar a Y; la de Y al volver; la del regreso sigue abierta.
        var tramos = new[]
        {
            new TramoNombramiento(1, Ingreso, Corte, 10),
            new TramoNombramiento(2, Corte, Corte.AddDays(30), 20),
            new TramoNombramiento(3, Corte.AddDays(30), null, 10),
        };
        Assert.Equal(Corte, PermanenciaCategoria.Fin(tramos, 1));
        Assert.Equal(Corte.AddDays(30), PermanenciaCategoria.Fin(tramos, 2));
        Assert.Null(PermanenciaCategoria.Fin(tramos, 3));
        Assert.Equal(Corte.AddDays(30), PermanenciaCategoria.Inicio(tramos, 3));
    }

    [Fact]
    public void fin_con_un_dia_de_hueco_es_el_hasta_del_nombramiento()
    {
        var tramos = new[] { new TramoNombramiento(1, Ingreso, Corte, 10), new TramoNombramiento(2, Corte.AddDays(1), null, 10) };
        Assert.Equal(Corte, PermanenciaCategoria.Fin(tramos, 1));
    }
}
