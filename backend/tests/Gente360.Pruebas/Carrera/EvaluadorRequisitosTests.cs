using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 16: evaluador de requisitos (semaforo por requisito). Reglas puras, sin BD.</summary>
public class EvaluadorRequisitosTests
{
    private static readonly RequisitoPuesto ManualLicenciatura =
        new(OrigenRequisitoPuesto.ManualVigente, NivelGrado.Licenciatura, [], "Manual de Puestos v2");

    private static AtestadoEstudio Grado(NivelGrado nivel, long id = 1, JuicioAfinidad? afinidad = null, bool reconocido = false) =>
        new("GradoAcademico", id, "Grado " + nivel, nivel, null, OrigenFinanciamiento.SinDeclarar, null, reconocido, afinidad, Verificado: true);

    private static AtestadoEstudio Curso(long id = 2, OrigenFinanciamiento fin = OrigenFinanciamiento.Propio, DateOnly? inicio = null,
        ModalidadCapacitacion mod = ModalidadCapacitacion.Aprovechamiento, string nombre = "Curso", JuicioAfinidad? afinidad = null, bool comprobante = true, bool verificado = true) =>
        new("Capacitacion", id, nombre, null, mod, fin, inicio ?? new DateOnly(2025, 3, 1), false, afinidad, comprobante, verificado);

    private static EntradaEstudio Entrada(IReadOnlyList<AtestadoEstudio> atestados, RequisitoPuesto? req = null, decimal? jornada = 1m,
        Condicion? condicion = Condicion.Propiedad, DecisionGlobal? esquema = DecisionGlobal.Permite, CalificacionEvaluacion? calif = CalificacionEvaluacion.MuyBueno,
        DateOnly? bachillerato = null) =>
        new(esquema, "motivo esquema", condicion is not null, condicion, jornada, 2025,
            calif is null ? null : new EvaluacionAnual { Anio = 2025, Calificacion = calif.Value, Fuente = "RH" },
            req ?? ManualLicenciatura, bachillerato ?? new DateOnly(2015, 1, 1), atestados);

    private static ItemSemaforo Item(ResultadoEstudio r, string codigo, long? atestadoId = null) =>
        r.Items.Single(i => i.Codigo == codigo && i.AtestadoId == atestadoId);

    [Fact]
    public void Estudio_muestra_semaforo_por_requisito()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1), Curso(2)]));

        foreach (var codigo in new[] { "EsquemaSalarial", "Puesto", "Jornada", "Evaluacion" })
            Assert.Equal(ResultadoRequisito.Cumple, Item(r, codigo).Resultado);
        foreach (var codigo in new[] { "TituloRequisito", "ReconocimientoUnico" })
            Assert.Equal(ResultadoRequisito.Cumple, Item(r, codigo, 1).Resultado);
        foreach (var codigo in new[] { "TituloRequisito", "Financiamiento", "FechaCurso", "ReconocimientoUnico" })
            Assert.Equal(ResultadoRequisito.Cumple, Item(r, codigo, 2).Resultado);
        // La afinidad nunca nace en verde: exige juicio con fundamento.
        Assert.Equal(ResultadoRequisito.PorRevisar, Item(r, "Afinidad", 1).Resultado);
    }

    [Fact]
    public void Titulo_requisito_del_puesto_no_cumple_y_queda_excluido()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Licenciatura, 1)]));
        var t = Item(r, "TituloRequisito", 1);
        Assert.Equal(ResultadoRequisito.NoCumple, t.Resultado);
        Assert.False(t.Legal);
        Assert.False(r.EsElegible("GradoAcademico", 1));
    }

    [Theory]
    [InlineData(OrigenFinanciamiento.SinDeclarar, ResultadoRequisito.PorRevisar)]
    [InlineData(OrigenFinanciamiento.Propio, ResultadoRequisito.Cumple)]
    [InlineData(OrigenFinanciamiento.InstitucionPublica, ResultadoRequisito.NoCumple)]
    [InlineData(OrigenFinanciamiento.ActividadGratuita, ResultadoRequisito.NoCumple)]
    public void Financiamiento_solo_cuenta_si_lo_pago_la_persona(OrigenFinanciamiento fin, ResultadoRequisito esperado) =>
        Assert.Equal(esperado, Item(EvaluadorRequisitos.Evaluar(Entrada([Curso(2, fin)])), "Financiamiento", 2).Resultado);

    [Fact]
    public void Fecha_del_curso_debe_ser_posterior_al_bachillerato()
    {
        var antes = EvaluadorRequisitos.Evaluar(Entrada([Curso(2, inicio: new DateOnly(2014, 1, 1))], bachillerato: new DateOnly(2015, 1, 1)));
        Assert.Equal(ResultadoRequisito.NoCumple, Item(antes, "FechaCurso", 2).Resultado);
        var sin = EvaluadorRequisitos.Evaluar(new EntradaEstudio(DecisionGlobal.Permite, "m", true, Condicion.Propiedad, 1m, 2025, null, ManualLicenciatura, null, [Curso(2)]));
        Assert.Equal(ResultadoRequisito.PorRevisar, Item(sin, "FechaCurso", 2).Resultado);
    }

    [Fact]
    public void Curso_propio_sin_comprobante_no_puntua_pero_no_bloquea_los_demas()
    {
        var afin = new JuicioAfinidad(true, "Afin.");
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1, afin), Curso(2, afinidad: afin, comprobante: false)]));
        var c = Item(r, "ComprobantePago", 2);
        Assert.Equal((ResultadoRequisito.NoCumple, false), (c.Resultado, c.Legal));
        Assert.False(r.EsElegible("Capacitacion", 2));
        Assert.True(r.PuedeAprobar);
        Assert.Equal(ResultadoRequisito.Cumple, Item(EvaluadorRequisitos.Evaluar(Entrada([Curso(2)])), "ComprobantePago", 2).Resultado);
    }

    [Fact]
    public void Grado_y_curso_no_propio_no_piden_comprobante()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1), Curso(2, OrigenFinanciamiento.InstitucionPublica, comprobante: false)]));
        Assert.DoesNotContain(r.Items, i => i.Codigo == "ComprobantePago");
    }

    [Fact]
    public void Atestado_que_dejo_de_estar_verificado_impide_aprobar()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Curso(2, afinidad: new JuicioAfinidad(true, "Afin."), verificado: false)]));
        Assert.Equal(ResultadoRequisito.PorRevisar, Item(r, "Verificacion", 2).Resultado);
        Assert.False(r.PuedeAprobar);
    }

    [Fact]
    public void Curso_de_asistencia_no_genera_puntos()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Curso(2, mod: ModalidadCapacitacion.Asistencia)]));
        Assert.Equal(ResultadoRequisito.NoCumple, Item(r, "Modalidad", 2).Resultado);
        Assert.False(r.EsElegible("Capacitacion", 2));
    }

    [Fact]
    public void Reconocimiento_previo_es_requisito_legal_incumplido()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1, reconocido: true)]));
        var u = Item(r, "ReconocimientoUnico", 1);
        Assert.Equal(ResultadoRequisito.NoCumple, u.Resultado);
        Assert.True(u.Legal);
        Assert.False(r.PuedeAprobar);
    }

    [Theory]
    [InlineData("Jornada")]
    [InlineData("Puesto")]
    [InlineData("Evaluacion")]
    [InlineData("EsquemaSalarial")]
    public void Requisito_legal_incumplido_impide_aprobar(string requisito)
    {
        var e = requisito switch
        {
            "Jornada" => Entrada([Grado(NivelGrado.Maestria)], jornada: 0.25m),
            "Puesto" => Entrada([Grado(NivelGrado.Maestria)], condicion: Condicion.Confianza),
            "Evaluacion" => Entrada([Grado(NivelGrado.Maestria)], calif: CalificacionEvaluacion.Bueno),
            _ => Entrada([Grado(NivelGrado.Maestria)], esquema: DecisionGlobal.BloqueaNuevos),
        };
        var r = EvaluadorRequisitos.Evaluar(e);
        var item = Item(r, requisito);
        Assert.Equal(ResultadoRequisito.NoCumple, item.Resultado);
        Assert.True(item.Legal);
        Assert.False(r.PuedeAprobar);
        Assert.NotEmpty(r.Bloqueos);
    }

    [Fact]
    public void Sin_legales_incumplidos_y_con_afinidad_fundamentada_se_puede_aprobar()
    {
        var afin = new JuicioAfinidad(true, "Maestr\u00eda en gesti\u00f3n p\u00fablica af\u00edn a las funciones del puesto.");
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1, afin)]));
        Assert.Empty(r.Bloqueos);
        Assert.True(r.PuedeAprobar);
        Assert.True(r.EsElegible("GradoAcademico", 1));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(true, null)]
    [InlineData(true, "   ")]
    [InlineData(false, "")]
    public void Afinidad_exige_fundamento_escrito(bool? afin, string? fundamento)
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1, new JuicioAfinidad(afin, fundamento))]));
        var a = Item(r, "Afinidad", 1);
        Assert.Equal(ResultadoRequisito.PorRevisar, a.Resultado);
        Assert.False(r.PuedeAprobar);
        Assert.False(r.EsElegible("GradoAcademico", 1));
    }

    [Fact]
    public void Afinidad_negada_con_fundamento_no_cumple_pero_no_bloquea_lo_legal()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1, new JuicioAfinidad(false, "No se relaciona con las funciones."))]));
        var a = Item(r, "Afinidad", 1);
        Assert.Equal(ResultadoRequisito.NoCumple, a.Resultado);
        Assert.False(a.Legal);
        Assert.Empty(r.Bloqueos);
        Assert.False(r.EsElegible("GradoAcademico", 1));
    }

    [Fact]
    public void Clase_con_manual_vigente_compara_atestados_con_requisitos()
    {
        var req = new RequisitoPuesto(OrigenRequisitoPuesto.ManualVigente, NivelGrado.Bachillerato, ["Excel avanzado"], "Manual de Puestos v3");
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Bachillerato, 1), Grado(NivelGrado.Maestria, 3), Curso(2, nombre: "Curso de Excel avanzado")], req));
        Assert.Equal(ResultadoRequisito.NoCumple, Item(r, "TituloRequisito", 1).Resultado); // el bachillerato es requisito
        Assert.Equal(ResultadoRequisito.Cumple, Item(r, "TituloRequisito", 3).Resultado);
        Assert.Equal(ResultadoRequisito.NoCumple, Item(r, "TituloRequisito", 2).Resultado); // la capacitacion es requisito
        Assert.Equal(OrigenRequisitoPuesto.ManualVigente, r.OrigenRequisitos);
    }

    [Fact]
    public void Clase_sin_manual_pide_requisito_a_mano()
    {
        var sin = new RequisitoPuesto(OrigenRequisitoPuesto.SinDefinir, null, [], "");
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1), Curso(2)], sin));
        Assert.Equal(ResultadoRequisito.PorRevisar, Item(r, "TituloRequisito", 1).Resultado);
        Assert.Equal(ResultadoRequisito.PorRevisar, Item(r, "TituloRequisito", 2).Resultado);
        Assert.Contains("a mano", Item(r, "TituloRequisito", 1).Detalle, StringComparison.OrdinalIgnoreCase);
        Assert.False(r.PuedeAprobar);

        // A mano exige tambien la fuente: sin fuente sigue por revisar.
        var sinFuente = new RequisitoPuesto(OrigenRequisitoPuesto.IndicadoAMano, NivelGrado.Maestria, [], " ");
        Assert.Equal(ResultadoRequisito.PorRevisar, Item(EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1)], sinFuente)), "TituloRequisito", 1).Resultado);

        var conFuente = new RequisitoPuesto(OrigenRequisitoPuesto.IndicadoAMano, NivelGrado.Maestria, [], "Oficio RH-12");
        Assert.Equal(ResultadoRequisito.NoCumple, Item(EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria, 1)], conFuente)), "TituloRequisito", 1).Resultado);
    }

    [Fact]
    public void Experiencia_aporta_cero_y_muestra_la_norma()
    {
        var r = EvaluadorRequisitos.Evaluar(Entrada([Grado(NivelGrado.Maestria)]));
        Assert.Equal(0m, r.Experiencia.Puntos);
        Assert.Contains("9635", r.Experiencia.Norma);
        Assert.Contains("42945-H", r.Experiencia.Norma);
    }

    [Theory]
    [InlineData("Licenciatura en Derecho", NivelGrado.Licenciatura)]
    [InlineData("Bachillerato universitario", NivelGrado.Bachillerato)]
    [InlineData("Maestr\u00eda profesional", NivelGrado.Maestria)]
    [InlineData("DOCTORADO", NivelGrado.Doctorado)]
    [InlineData("Especialidad", NivelGrado.Especialidad)]
    public void Nivel_de_grado_se_deduce_del_nombre_del_catalogo(string nombre, NivelGrado esperado) =>
        Assert.Equal(esperado, EvaluadorRequisitos.NivelGradoDesdeNombre(nombre));

    [Theory]
    [InlineData("Bachillerato en Educaci\u00f3n Media")]
    [InlineData("T\u00e9cnico medio")]
    [InlineData(null)]
    public void Nombres_no_universitarios_no_se_interpretan(string? nombre) =>
        Assert.Null(EvaluadorRequisitos.NivelGradoDesdeNombre(nombre));
}
