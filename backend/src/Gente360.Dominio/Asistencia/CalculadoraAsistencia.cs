using Gente360.Dominio.Comun;

namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Servicio de dominio (sin estado propio) que para una persona y rango produce el <see cref="EstadoDia"/> de cada
/// dia, comparando las marcas contra el horario esperado y conciliando con las coberturas aprobadas (vacaciones,
/// incapacidades, permisos, feriados). Las horas se leen en hora local de Costa Rica (UTC-6, sin horario de verano).
/// </summary>
public sealed class CalculadoraAsistencia(
    IAsignacionJornadaRepositorio asignaciones,
    IJornadaRepositorio jornadas,
    IMarcaRepositorio marcas,
    ISolicitudAsistenciaRepositorio solicitudes,
    ICoberturasAsistencia coberturas,
    IReloj reloj)
{
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    public async Task<IReadOnlyList<ResultadoDia>> CalcularAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        var rango = await coberturas.DePersonaEnRangoAsync(inst, personaId, desde, hasta, ct);
        var hoy = reloj.HoyCR();

        var cacheDias = new Dictionary<long, IReadOnlyList<JornadaDia>>();
        var cacheJornada = new Dictionary<long, Jornada?>();

        var resultados = new List<ResultadoDia>();
        for (var f = desde; f <= hasta; f = f.AddDays(1))
            resultados.Add(await CalcularDiaAsync(inst, personaId, f, rango, hoy, cacheDias, cacheJornada, ct));
        return resultados;
    }

    private async Task<ResultadoDia> CalcularDiaAsync(long inst, long personaId, DateOnly f, CoberturasRango rango, DateOnly hoy,
        Dictionary<long, IReadOnlyList<JornadaDia>> cacheDias, Dictionary<long, Jornada?> cacheJornada, CancellationToken ct)
    {
        // 1. Jornada esperada: sin asignacion vigente, o dia no laborable -> NoLaborable.
        var asignacion = await asignaciones.VigenteAsync(inst, personaId, f, ct);
        if (asignacion is null) return new ResultadoDia(f, EstadoDia.NoLaborable);

        if (!cacheDias.TryGetValue(asignacion.JornadaId, out var dias))
            cacheDias[asignacion.JornadaId] = dias = await jornadas.DiasAsync(inst, asignacion.JornadaId, ct);

        var dia = dias.FirstOrDefault(x => x.DiaSemana == ADiaSemana(f.DayOfWeek));
        if (dia is null || !dia.EsLaborable) return new ResultadoDia(f, EstadoDia.NoLaborable);

        // 2. Feriado activo -> Feriado.
        if (rango.Feriados.Contains(f)) return new ResultadoDia(f, EstadoDia.Feriado);

        // 3. Cobertura por ausencia aprobada de dia completo -> AusenteJustificado.
        var cobDia = rango.Coberturas.FirstOrDefault(c => c.EsDiaCompleto && c.CubreFecha(f));
        if (cobDia is not null) return new ResultadoDia(f, EstadoDia.AusenteJustificado, Cobertura: cobDia.Tipo.ToString());

        // 3b. Permiso por horas: recorta el borde del horario esperado (sin tocar una franja intermedia).
        var entradaEsp = dia.HoraEntrada;
        var salidaEsp = dia.HoraSalida;
        foreach (var c in rango.Coberturas.Where(c => c.Tipo == TipoCobertura.PermisoHoras && c.CubreFecha(f)
                                                       && c.HoraInicio is not null && c.HoraFin is not null))
        {
            // Cubre el inicio de la jornada: la entrada esperada se corre hasta el fin del permiso.
            if (c.HoraInicio!.Value <= dia.HoraEntrada && c.HoraFin!.Value > dia.HoraEntrada && c.HoraFin.Value > entradaEsp)
                entradaEsp = c.HoraFin.Value;
            // Cubre el final de la jornada: la salida esperada se adelanta hasta el inicio del permiso.
            if (c.HoraFin!.Value >= dia.HoraSalida && c.HoraInicio!.Value < dia.HoraSalida && c.HoraInicio.Value < salidaEsp)
                salidaEsp = c.HoraInicio.Value;
        }

        // 4. Marcas efectivas: primera entrada y ultima salida, con la correccion aprobada que sustituya/complete.
        var marcasDia = await marcas.DelDiaAsync(inst, personaId, f, ct);
        var aprobadas = await solicitudes.AprobadasDelDiaAsync(inst, personaId, f, ct);
        var correccion = aprobadas.FirstOrDefault(s => s.Tipo == TipoSolicitudAsistencia.CorreccionMarca);

        var entradaMarca = marcasDia.Where(m => m.Tipo == TipoMarca.Entrada).Select(m => (TimeOnly?)HoraCR(m.Momento)).FirstOrDefault();
        var salidaMarca = marcasDia.Where(m => m.Tipo == TipoMarca.Salida).Select(m => (TimeOnly?)HoraCR(m.Momento)).LastOrDefault();

        var entrada = correccion?.HoraEntradaPropuesta ?? entradaMarca;
        var salida = correccion?.HoraSalidaPropuesta ?? salidaMarca;

        var tolEntrada = await ToleranciaEntradaAsync(inst, asignacion.JornadaId, cacheJornada, ct);
        var tolSalida = await ToleranciaSalidaAsync(inst, asignacion.JornadaId, cacheJornada, ct);

        // 6. Sin marcas ni cobertura: justificacion aprobada o ausencia injustificada.
        if (entrada is null && salida is null)
        {
            if (aprobadas.Any(s => s.Tipo == TipoSolicitudAsistencia.JustificacionAusencia))
                return new ResultadoDia(f, EstadoDia.AusenteJustificado, Cobertura: nameof(TipoSolicitudAsistencia.JustificacionAusencia));
            // Hoy aun no termina y un dia futuro aun no llega: sin marcas todavia no es una ausencia.
            return new ResultadoDia(f, f >= hoy ? EstadoDia.EnCurso : EstadoDia.AusenteInjustificado,
                EntradaEsperada: entradaEsp, SalidaEsperada: salidaEsp,
                ToleranciaEntradaMinutos: tolEntrada, ToleranciaSalidaMinutos: tolSalida);
        }


        // 5/4. Marca incompleta (una sin su par), salvo que hoy el dia siga en curso.
        if (entrada is null || salida is null)
        {
            if (entrada is not null && salida is null && f == hoy)
            {
                // Dia en curso: la salida aun puede llegar; se evalua solo la entrada.
                var tardeEnCurso = Tarde(entrada.Value, entradaEsp, tolEntrada);
                return tardeEnCurso > 0
                    ? new ResultadoDia(f, EstadoDia.Tardia, entrada, null, tardeEnCurso,
                        Justificado: aprobadas.Any(s => s.Tipo == TipoSolicitudAsistencia.JustificacionTardia),
                        EntradaEsperada: entradaEsp, SalidaEsperada: salidaEsp,
                ToleranciaEntradaMinutos: tolEntrada, ToleranciaSalidaMinutos: tolSalida)
                    : new ResultadoDia(f, EstadoDia.Completo, entrada, null, EntradaEsperada: entradaEsp, SalidaEsperada: salidaEsp,
                ToleranciaEntradaMinutos: tolEntrada, ToleranciaSalidaMinutos: tolSalida);
            }
            return new ResultadoDia(f, EstadoDia.MarcaIncompleta, entrada, salida, EntradaEsperada: entradaEsp, SalidaEsperada: salidaEsp,
                ToleranciaEntradaMinutos: tolEntrada, ToleranciaSalidaMinutos: tolSalida);
        }

        // 5. Comparacion contra el horario (recortado) + tolerancia.
        var tarde = Tarde(entrada.Value, entradaEsp, tolEntrada);
        var temprano = Temprano(salida.Value, salidaEsp, tolSalida);
        var estado = (tarde > 0, temprano > 0) switch
        {
            (false, false) => EstadoDia.Completo,
            (true, false) => EstadoDia.Tardia,
            (false, true) => EstadoDia.SalidaTemprana,
            (true, true) => EstadoDia.TardiaYSalidaTemprana,
        };

        // Justificado solo si TODA excepcion del dia tiene su justificacion aprobada; el Estado no cambia.
        var tardiaJustificada = aprobadas.Any(s => s.Tipo == TipoSolicitudAsistencia.JustificacionTardia);
        var tempranaJustificada = aprobadas.Any(s => s.Tipo == TipoSolicitudAsistencia.JustificacionSalidaTemprana);
        var justificado = estado switch
        {
            EstadoDia.Tardia => tardiaJustificada,
            EstadoDia.SalidaTemprana => tempranaJustificada,
            EstadoDia.TardiaYSalidaTemprana => tardiaJustificada && tempranaJustificada,
            _ => false,
        };
        return new ResultadoDia(f, estado, entrada, salida,
            tarde > 0 ? tarde : null, temprano > 0 ? temprano : null, Justificado: justificado,
            EntradaEsperada: entradaEsp, SalidaEsperada: salidaEsp,
                ToleranciaEntradaMinutos: tolEntrada, ToleranciaSalidaMinutos: tolSalida);
    }

    private async Task<int> ToleranciaEntradaAsync(long inst, long jornadaId, Dictionary<long, Jornada?> cache, CancellationToken ct) =>
        (await JornadaAsync(inst, jornadaId, cache, ct))?.ToleranciaEntradaMinutos ?? 0;

    private async Task<int> ToleranciaSalidaAsync(long inst, long jornadaId, Dictionary<long, Jornada?> cache, CancellationToken ct) =>
        (await JornadaAsync(inst, jornadaId, cache, ct))?.ToleranciaSalidaMinutos ?? 0;

    private async Task<Jornada?> JornadaAsync(long inst, long jornadaId, Dictionary<long, Jornada?> cache, CancellationToken ct)
    {
        if (!cache.TryGetValue(jornadaId, out var j))
            cache[jornadaId] = j = await jornadas.ObtenerAsync(inst, jornadaId, ct);
        return j;
    }

    /// <summary>Minutos de tardanza respecto a la hora esperada; 0 si cae dentro de la tolerancia.</summary>
    private static int Tarde(TimeOnly real, TimeOnly esperado, int tolerancia)
    {
        var min = (int)Math.Round((real.ToTimeSpan() - esperado.ToTimeSpan()).TotalMinutes);
        return min > tolerancia ? min : 0;
    }

    /// <summary>Minutos de salida anticipada respecto a la hora esperada; 0 si cae dentro de la tolerancia.</summary>
    private static int Temprano(TimeOnly real, TimeOnly esperado, int tolerancia)
    {
        var min = (int)Math.Round((esperado.ToTimeSpan() - real.ToTimeSpan()).TotalMinutes);
        return min > tolerancia ? min : 0;
    }

    private static TimeOnly HoraCR(DateTimeOffset momento) => TimeOnly.FromTimeSpan(momento.ToOffset(OffsetCR).TimeOfDay);

    private static DiaSemana ADiaSemana(DayOfWeek d) => d == DayOfWeek.Sunday ? DiaSemana.Domingo : (DiaSemana)(int)d;
}
