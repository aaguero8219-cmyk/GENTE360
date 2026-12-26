using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Juicio de afinidad que el analista escribe para un atestado (HU-CAR-11): sin fundamento no vale.</summary>
public sealed record JuicioEntrada(string Tipo, long Id, bool? Afin, string? Fundamento);

/// <summary>Requisito del puesto indicado a mano cuando la clase no tiene manual vigente (HU-CAR-09): grado exigido (nombre del nivel), capacitaciones y la fuente.</summary>
public sealed record RequisitoManoEntrada(string? GradoRequerido, IReadOnlyList<string>? Capacitaciones, string? Fuente);

/// <param name="HorasSobrantes">Saldo que queda en la modalidad tras el curso (0 en grados).</param>
/// <param name="Causa">Por que no suma (o suma menos); null si otorga sus puntos completos.</param>
/// <param name="ReglaId">Regla aplicada (solo lineas que puntuaron); Norma y AniosVigencia salen de ella. Modalidad/HorasCurso/HorasUsadas solo en cursos efectivamente calculados (alimentan el saldo de horas al resolver).</param>
public sealed record LineaCalculo(string AtestadoTipo, long AtestadoId, string Nombre, decimal Puntos, decimal HorasSobrantes, string? Causa,
    long? ReglaId = null, string? Norma = null, int AniosVigencia = 0, ModalidadCurso? Modalidad = null, decimal HorasCurso = 0m, decimal HorasUsadas = 0m);

/// <param name="MontoReferencia">Puntos nuevos x valor del punto x proporcion de jornada (monto mensual de referencia; no se paga aqui).</param>
public sealed record CalculoEstudio(IReadOnlyList<LineaCalculo> Lineas, decimal PuntosNuevos, decimal ValorPunto, decimal MontoReferencia, ResultadoGlobal Global, decimal Proporcion = 1m);

public sealed record EstudioCarreraResultado(SolicitudCarrera Solicitud, ResultadoEstudio Semaforo, CalculoEstudio? Calculo);

public interface IEstudioCarrera
{
    /// <summary>
    /// Reune los datos de la solicitud y evalua el semaforo. Con <paramref name="calcular"/> tambien puntua los atestados elegibles (cursos por
    /// modalidad con saldo de horas, grados) y aplica el control de salario global a los puntos nuevos. No persiste nada.
    /// </summary>
    Task<EstudioCarreraResultado> EstudiarAsync(SolicitudCarrera solicitud, bool calcular, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct);
}

/// <summary>
/// Orquestador del estudio (Inc 27, T16): lee los atestados de <c>solicitud_carrera_atestado</c>, el nombramiento/jornada vigentes, la clase y su Manual
/// de Puestos VIGENTE (DescripcionPuesto en estado Vigente: grado del catalogo y items de Capacitacion), la evaluacion del anio anterior y el salario de
/// referencia; delega el semaforo a <see cref="EvaluadorRequisitos"/> y el puntaje a las calculadoras de cursos y grados.
/// Requisito a mano: solo se usa cuando la clase NO tiene manual vigente (con manual vigente manda el manual).
/// </summary>
public sealed class EstudioCarrera(Gente360DbContext db, IReloj reloj, IReglasCarrera reglas, IControlSalarioGlobal control) : IEstudioCarrera
{
    public async Task<EstudioCarreraResultado> EstudiarAsync(SolicitudCarrera sol, bool calcular, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct)
    {
        var inst = sol.InstitucionId;
        var hoy = reloj.HoyCR();
        var sel = await db.SolicitudesCarreraAtestados.AsNoTracking().Where(a => a.InstitucionId == inst && a.SolicitudId == sol.Id).ToListAsync(ct);
        var gradoIds = sel.Where(a => a.AtestadoTipo == "GradoAcademico").Select(a => a.AtestadoId).ToList();
        var cursoIds = sel.Where(a => a.AtestadoTipo == "Capacitacion").Select(a => a.AtestadoId).ToList();

        var grados = await (from g in db.GradosAcademicos.AsNoTracking()
                            join n in db.NivelesAcademicos.AsNoTracking() on g.NivelAcademicoId equals n.Id
                            where g.InstitucionId == inst && g.PersonaId == sol.PersonaId && gradoIds.Contains(g.Id)
                            select new { g.Id, g.Titulo, g.OrigenLicenciatura, NivelNombre = n.Nombre }).ToListAsync(ct);
        var cursos = await db.Capacitaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.PersonaId == sol.PersonaId && cursoIds.Contains(c.Id)).ToListAsync(ct);

        // Lo enviado en esta peticion manda; lo demas sale de lo persistido (T19: el POST del estudio ya no es amnesico).
        var persistidos = await db.JuiciosCarrera.AsNoTracking().Where(j => j.InstitucionId == inst && j.SolicitudId == sol.Id).ToListAsync(ct);
        JuicioAfinidad? Juicio(string tipo, long id) =>
            juicios?.FirstOrDefault(j => j.Tipo == tipo && j.Id == id) is { } j ? new JuicioAfinidad(j.Afin, j.Fundamento)
            : persistidos.FirstOrDefault(p => p.AtestadoTipo == tipo && p.AtestadoId == id) is { } p ? new JuicioAfinidad(p.Afin, p.Fundamento) : null;
        aMano ??= RequisitoPersistido(sol);
        var atestados = new List<AtestadoEstudio>();
        foreach (var g in grados.OrderBy(g => g.Id))
            atestados.Add(new AtestadoEstudio("GradoAcademico", g.Id, g.Titulo, EvaluadorRequisitos.NivelGradoDesdeNombre(g.NivelNombre), null,
                OrigenFinanciamiento.SinDeclarar, null, await ReconocidoAsync("GradoAcademico", g.Id, ct), Juicio("GradoAcademico", g.Id)));
        foreach (var c in cursos.OrderBy(c => c.FechaInicio).ThenBy(c => c.Id))
            atestados.Add(new AtestadoEstudio("Capacitacion", c.Id, c.Nombre, null, c.Modalidad, c.Financiamiento, c.FechaInicio,
                await ReconocidoAsync("Capacitacion", c.Id, ct), Juicio("Capacitacion", c.Id)));

        var nombramiento = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PersonaId == sol.PersonaId && n.VigenciaDesde <= hoy && (n.VigenciaHasta == null || n.VigenciaHasta > hoy))
            .OrderByDescending(n => n.VigenciaDesde).FirstOrDefaultAsync(ct);
        ClasePuesto? clase = null;
        CategoriaSalarial? categoria = null;
        decimal? proporcion = null;
        if (nombramiento is not null)
        {
            clase = await db.ClasesPuesto.AsNoTracking().Where(c => c.InstitucionId == inst && (c.Codigo == nombramiento.Clase || c.Nombre == nombramiento.Clase))
                .OrderBy(c => c.Codigo == nombramiento.Clase ? 0 : 1).FirstOrDefaultAsync(ct);
            if (clase?.CategoriaSalarialId is { } catId)
                categoria = await db.CategoriasSalariales.AsNoTracking().FirstOrDefaultAsync(c => c.InstitucionId == inst && c.Id == catId, ct);
            if (nombramiento.JornadaId is { } jId)
                proporcion = await db.Jornadas.AsNoTracking().Where(j => j.InstitucionId == inst && j.Id == jId).Select(j => (decimal?)j.Proporcion).FirstOrDefaultAsync(ct);
        }

        var anioEval = hoy.Year - 1;
        var evaluacion = await db.EvaluacionesAnuales.AsNoTracking().FirstOrDefaultAsync(e => e.InstitucionId == inst && e.PersonaId == sol.PersonaId && e.Anio == anioEval, ct);
        var salarioRef = await db.SalariosReferencia.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == sol.PersonaId)
            .OrderByDescending(s => s.FechaCorte).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        var meses = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => (int?)p.MesesValidezSalarioReferencia).FirstOrDefaultAsync(ct) ?? 6;
        var bachilleratos = await (from g in db.GradosAcademicos.AsNoTracking()
                                   join n in db.NivelesAcademicos.AsNoTracking() on g.NivelAcademicoId equals n.Id
                                   where g.InstitucionId == inst && g.PersonaId == sol.PersonaId && g.EstadoVerificacion == EstadoVerificacion.Verificado
                                   select new { g.FechaObtencion, n.Nombre }).ToListAsync(ct);
        DateOnly? fechaBachillerato = bachilleratos.Where(b => EvaluadorRequisitos.NivelGradoDesdeNombre(b.Nombre) == NivelGrado.Bachillerato)
            .Select(b => (DateOnly?)b.FechaObtencion).Min();

        var requisito = await RequisitoDeClaseAsync(db, inst, clase, aMano, ct);
        EntradaEstudio Entrada(DecisionGlobal? decision, string? motivo) => new(decision, motivo, nombramiento is not null, nombramiento?.Condicion, proporcion,
            anioEval, evaluacion, requisito, fechaBachillerato, atestados);

        if (!calcular)
        {
            var g0 = control.Evaluar(sol.PersonaId, 0m, categoria, salarioRef, 0m, hoy, meses);
            return new EstudioCarreraResultado(sol, EvaluadorRequisitos.Evaluar(Entrada(g0.Decision, g0.Motivo)), null);
        }

        // La elegibilidad por atestado no depende del esquema: se puntua primero y despues se aplica el control de global a los puntos nuevos.
        var previo = EvaluadorRequisitos.Evaluar(Entrada(null, null));
        var valor = (await reglas.ValorPuntoVigenteAsync(hoy, ct))?.Monto ?? 0m;
        var lineas = await PuntuarAsync(sol.PersonaId, inst, hoy, previo, grados.Select(g => (g.Id, g.Titulo, g.NivelNombre, g.OrigenLicenciatura)).ToList(), cursos, ct);
        var puntos = lineas.Sum(l => l.Puntos);
        var global = control.Evaluar(sol.PersonaId, puntos, categoria, salarioRef, valor, hoy, meses);
        var semaforo = EvaluadorRequisitos.Evaluar(Entrada(global.Decision, global.Motivo));
        return new EstudioCarreraResultado(sol, semaforo, new CalculoEstudio(lineas, puntos, valor, puntos * valor * (proporcion ?? 1m), global, proporcion ?? 1m));
    }

    /// <summary>Requisito a mano que el analista dejo guardado en la solicitud (T19); null si nunca se indico.</summary>
    private static RequisitoManoEntrada? RequisitoPersistido(SolicitudCarrera s) =>
        s.RequisitoGrado is null && s.RequisitoCapacitaciones is null && s.RequisitoFuente is null
            ? null
            : new RequisitoManoEntrada(s.RequisitoGrado, s.RequisitoCapacitaciones?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), s.RequisitoFuente);

    private Task<bool> ReconocidoAsync(string tipo, long id, CancellationToken ct) =>
        db.Reconocimientos.AsNoTracking().AnyAsync(r => r.Origen == OrigenReconocimiento.Local && r.AtestadoTipo == tipo && r.AtestadoId == id, ct);

    internal static async Task<RequisitoPuesto> RequisitoDeClaseAsync(Gente360DbContext db, long inst, ClasePuesto? clase, RequisitoManoEntrada? aMano, CancellationToken ct)
    {
        // Manual VIGENTE de la clase: la unica version en estado Vigente (indice unico parcial por clase). Inhabilitadas/borradores no cuentan.
        var vigente = clase is null ? null : await db.DescripcionesPuesto.AsNoTracking()
            .FirstOrDefaultAsync(d => d.InstitucionId == inst && d.ClasePuestoId == clase.Id && d.Estado == EstadoDescripcionPuesto.Vigente, ct);
        if (vigente is not null)
        {
            var gradoNombre = vigente.CatalogoGradoAcademicoId is { } gid
                ? await db.CatalogoGradosAcademicos.AsNoTracking().Where(g => g.InstitucionId == inst && g.Id == gid).Select(g => g.Nombre).FirstOrDefaultAsync(ct)
                : null;
            var caps = await db.ItemsDescripcionPuesto.AsNoTracking()
                .Where(i => i.InstitucionId == inst && i.DescripcionPuestoId == vigente.Id && i.Tipo == TipoItemDescripcion.Capacitacion)
                .OrderBy(i => i.Orden).Select(i => i.Texto).ToListAsync(ct);
            return new RequisitoPuesto(OrigenRequisitoPuesto.ManualVigente, EvaluadorRequisitos.NivelGradoDesdeNombre(gradoNombre), caps,
                $"Manual de Puestos, clase {clase!.Codigo}, versi\u00f3n {vigente.Version}");
        }
        if (aMano is not null)
            return new RequisitoPuesto(OrigenRequisitoPuesto.IndicadoAMano, EvaluadorRequisitos.NivelGradoDesdeNombre(aMano.GradoRequerido),
                aMano.Capacitaciones ?? [], aMano.Fuente ?? "");
        return new RequisitoPuesto(OrigenRequisitoPuesto.SinDefinir, null, [], "");
    }

    private async Task<List<LineaCalculo>> PuntuarAsync(long personaId, long inst, DateOnly hoy, ResultadoEstudio previo,
        List<(long Id, string Titulo, string NivelNombre, OrigenLicenciatura? Origen)> grados, List<Capacitacion> cursos, CancellationToken ct)
    {
        var lineas = new List<LineaCalculo>();
        // Grados (spec 8): cada uno conserva su propio plazo; el puntaje sale de ReglaCarrera.
        foreach (var g in grados.OrderBy(g => g.Id))
        {
            if (previo.Items.Any(i => i.AtestadoTipo == "GradoAcademico" && i.AtestadoId == g.Id && i.Codigo == "TituloRequisito" && i.Resultado == ResultadoRequisito.NoCumple)
                && EvaluadorRequisitos.NivelGradoDesdeNombre(g.NivelNombre) is { } nivelReq)
            {
                // Titulo requisito del puesto: la calculadora de grados lo excluye con su causa (0 puntos).
                var excluido = CalculadoraPuntosGrados.Calcular(nivelReq, g.Origen, true, new ReglaCarrera());
                lineas.Add(new("GradoAcademico", g.Id, g.Titulo, excluido.Puntos, 0m, excluido.Causa));
                continue;
            }
            if (previo.MotivoNoElegible("GradoAcademico", g.Id) is { } motivo) { lineas.Add(new("GradoAcademico", g.Id, g.Titulo, 0m, 0m, motivo)); continue; }
            var nivel = EvaluadorRequisitos.NivelGradoDesdeNombre(g.NivelNombre)!.Value;
            try
            {
                var regla = await reglas.VigenteParaAsync(CalculadoraPuntosGrados.TipoAtestadoPara(nivel, g.Origen), hoy, ct);
                if (regla is null) { lineas.Add(new("GradoAcademico", g.Id, g.Titulo, 0m, 0m, "No hay una regla de puntaje vigente para este nivel.")); continue; }
                var r = CalculadoraPuntosGrados.Calcular(nivel, g.Origen, false, regla);
                lineas.Add(new("GradoAcademico", g.Id, g.Titulo, r.Puntos, 0m, r.Causa, regla.Id, regla.Norma, regla.AniosVigencia));
            }
            catch (ArgumentException ex)
            {
                lineas.Add(new("GradoAcademico", g.Id, g.Titulo, 0m, 0m, ex.Message));
            }
        }

        // Cursos: por modalidad con saldo de horas encadenado; el tope total de capacitacion (si el regimen lo activa) vive aqui.
        var saldos = (await db.SaldosHorasCarrera.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == personaId).ToListAsync(ct))
            .GroupBy(s => s.Modalidad).ToDictionary(x => x.Key, x => x.Sum(s => s.HorasDisponibles));
        var existenteCap = await db.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.PersonaId == personaId && r.Estado == EstadoReconocimiento.Vigente && r.AtestadoTipo == "Capacitacion")
            .SumAsync(r => (decimal?)r.Puntos, ct) ?? 0m;
        var acumuladoCap = 0m;
        foreach (var c in cursos.OrderBy(c => c.FechaInicio).ThenBy(c => c.Id))
        {
            if (previo.MotivoNoElegible("Capacitacion", c.Id) is { } motivo) { lineas.Add(new("Capacitacion", c.Id, c.Nombre, 0m, 0m, motivo)); continue; }
            var modalidad = c.Modalidad == ModalidadCapacitacion.Aprovechamiento ? ModalidadCurso.Aprovechamiento : ModalidadCurso.Participacion;
            var regla = await reglas.VigenteParaAsync(modalidad.ToString(), hoy, ct);
            if (regla is null) { lineas.Add(new("Capacitacion", c.Id, c.Nombre, 0m, 0m, "No hay una regla de puntaje vigente para esta modalidad.")); continue; }
            var r = CalculadoraPuntosCursos.Calcular(modalidad, c.Horas, saldos.GetValueOrDefault(modalidad), regla);
            var puntos = r.Puntos;
            string? causa = null;
            if (regla.TopeTotalCapacitacion is { } tope)
            {
                var disponible = Math.Max(0m, tope - existenteCap - acumuladoCap);
                if (puntos > disponible) { puntos = disponible; causa = $"Se aplic\u00f3 el tope total de capacitaci\u00f3n ({tope} puntos)."; }
            }
            acumuladoCap += puntos;
            saldos[modalidad] = r.HorasSobrantes;
            lineas.Add(new("Capacitacion", c.Id, c.Nombre, puntos, r.HorasSobrantes, causa, regla.Id, regla.Norma, regla.AniosVigencia, modalidad, c.Horas, puntos * (regla.HorasPorPunto ?? 0m)));
        }
        return lineas;
    }

}
