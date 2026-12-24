using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Notificaciones;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Detector de excepciones de asistencia del dia en curso (pase de EVENTOS del worker). Por cada persona ACTIVA con
/// jornada vigente hoy: corre la <see cref="CalculadoraAsistencia"/> (fuente unica de verdad), persiste el snapshot
/// <see cref="DiaAsistencia"/> y avisa al FUNCIONARIO (in-app + push) de entrada/salida sin marcar, tardia, salida
/// temprana o ausencia injustificada. Idempotente por <c>asist:&lt;tipo&gt;:&lt;persona&gt;:&lt;fecha&gt;:&lt;usuario&gt;</c>
/// (el indice unico es por institucion+clave, asi que el usuario va en la clave para personas con varias cuentas).
/// La hora esperada y la tolerancia salen de la jornada vigente (JornadaDia + Jornada.Tolerancia*Minutos).
/// </summary>
public sealed class GeneradorAsistencia(
    IAsignacionJornadaRepositorio asignaciones,
    IJornadaRepositorio jornadas,
    CalculadoraAsistencia calculadora,
    IDiaAsistenciaRepositorio dias,
    INotificacionRepositorio notificaciones,
    IEntregaRepositorio entregas,
    ResolutorDestinatarios resolutor)
{
    // America/Costa_Rica = UTC-6 todo el ano (igual que el worker y la calculadora).
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    public async Task<int> GenerarEventosAsync(long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct = default)
    {
        var horaAhora = TimeOnly.FromTimeSpan(ahora.ToOffset(OffsetCR).TimeOfDay);
        var creadas = 0;

        foreach (var personaId in await asignaciones.PersonasConJornadaAsync(inst, hoy, ct))
        {
            var res = (await calculadora.CalcularAsync(inst, personaId, hoy, hoy, ct)).FirstOrDefault();
            if (res is null) continue;

            await dias.UpsertAsync(inst, new DiaAsistencia
            {
                PersonaId = personaId, Fecha = hoy, Estado = res.Estado,
                HoraEntradaEfectiva = res.HoraEntradaEfectiva, HoraSalidaEfectiva = res.HoraSalidaEfectiva,
                MinutosTarde = res.MinutosTarde, MinutosSalidaTemprana = res.MinutosSalidaTemprana,
                Justificado = res.Justificado, Cobertura = res.Cobertura, Procesado = ahora,
            }, ct);

            var tipos = await TiposAplicablesAsync(inst, personaId, hoy, horaAhora, res, ct);
            if (tipos.Count == 0) continue;

            var snapshot = await dias.ObtenerAsync(inst, personaId, hoy, ct);
            if (snapshot is null) continue;
            foreach (var (tipo, titulo, cuerpo) in tipos)
                creadas += await EmitirAsync(inst, tipo, titulo, cuerpo, snapshot.Id, personaId, hoy, ahora, ct);
        }
        return creadas;
    }

    private async Task<List<(string Tipo, string Titulo, string Cuerpo)>> TiposAplicablesAsync(
        long inst, long personaId, DateOnly hoy, TimeOnly horaAhora, ResultadoDia res, CancellationToken ct)
    {
        var lista = new List<(string, string, string)>();

        if (res.Estado is EstadoDia.Tardia or EstadoDia.TardiaYSalidaTemprana && !res.Justificado)
            lista.Add(("asistencia_tardia", "Entrada tard\u00eda",
                $"Registraste tu entrada con {res.MinutosTarde} minutos de atraso. Puedes justificarla desde Mi asistencia."));
        if (res.Estado is EstadoDia.SalidaTemprana or EstadoDia.TardiaYSalidaTemprana && !res.Justificado)
            lista.Add(("asistencia_salida_temprana", "Salida anticipada",
                $"Registraste tu salida {res.MinutosSalidaTemprana} minutos antes de lo esperado. Puedes justificarla desde Mi asistencia."));
        // La ausencia solo se conoce con el dia CERRADO (hoy la calculadora devuelve EnCurso). La emision para dias
        // cerrados la alimenta el pase DIARIO (Task 10 pasara los dias recien cerrados por esta misma logica).
        if (res.Estado == EstadoDia.AusenteInjustificado)
            lista.Add(("asistencia_ausencia_injustificada", "Ausencia sin justificar",
                "No tienes marcas ni justificaci\u00f3n para hoy. Puedes justificar la ausencia desde Mi asistencia."));

        // Marca faltante: requiere la jornada del dia para saber la hora esperada y la tolerancia.
        var sinEntrada = res.Estado == EstadoDia.EnCurso && res.HoraEntradaEfectiva is null;
        var sinSalida = res.HoraEntradaEfectiva is not null && res.HoraSalidaEfectiva is null
            && res.Estado is not (EstadoDia.AusenteJustificado or EstadoDia.AusenteInjustificado);
        // Horas esperadas EFECTIVAS (recortadas por permisos por horas) que expone la calculadora; la tolerancia sale de la jornada.
        if ((sinEntrada && res.EntradaEsperada is not null) || (sinSalida && res.SalidaEsperada is not null))
        {
            var asignacion = await asignaciones.VigenteAsync(inst, personaId, hoy, ct);
            if (asignacion is not null)
            {
                var jornada = await jornadas.ObtenerAsync(inst, asignacion.JornadaId, ct);
                {
                    if (sinEntrada && res.EntradaEsperada is { } ee && horaAhora > ee.AddMinutes(jornada?.ToleranciaEntradaMinutos ?? 0))
                        lista.Add(("asistencia_marca_entrada_faltante", "Marca de entrada pendiente",
                            "A\u00fan no registras tu entrada de hoy. Si ya est\u00e1s laborando, m\u00e1rcala o solicita una correcci\u00f3n."));
                    if (sinSalida && res.SalidaEsperada is { } se && horaAhora > se.AddMinutes(jornada?.ToleranciaSalidaMinutos ?? 0))
                        lista.Add(("asistencia_marca_salida_faltante", "Marca de salida pendiente",
                            "Tu jornada de hoy ya termin\u00f3 y no registras la salida. M\u00e1rcala o solicita una correcci\u00f3n."));
                }
            }
        }
        return lista;
    }

    private async Task<int> EmitirAsync(long inst, string tipo, string titulo, string cuerpo, long snapshotId,
        long personaId, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct)
    {
        var espec = CatalogoTiposNotificacion.Para(tipo);
        if (espec is null) return 0;

        var destinatarios = new HashSet<long>();
        foreach (var regla in espec.Destinos)
            foreach (var uid in await resolutor.ResolverAsync(inst, regla, "diaasistencia", snapshotId.ToString(), ct))
                destinatarios.Add(uid);

        var fecha = hoy.ToString("yyyy-MM-dd");
        var creadas = 0;
        foreach (var uid in destinatarios)
        {
            var n = new Notificacion
            {
                InstitucionId = inst,
                UsuarioId = uid,
                Tipo = tipo,
                Severidad = espec.Severidad,
                Titulo = titulo,
                Cuerpo = cuerpo,
                Ruta = "/mi-asistencia",
                EntidadTipo = "diaasistencia",
                EntidadId = snapshotId.ToString(),
                ClaveDedup = $"asist:{tipo}:{personaId}:{fecha}:{uid}",
                Leida = false,
                FechaCreacion = ahora,
            };
            if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
            {
                creadas++;
                if (espec.Canales.Count > 0) await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
            }
        }
        return creadas;
    }

}
