using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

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
    ResolutorDestinatarios resolutor,
    Gente360DbContext db)
{
    // America/Costa_Rica = UTC-6 todo el ano (igual que el worker y la calculadora).
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    /// <summary>Ventana acotada (dias hacia atras desde hoy) del relleno de dias cerrados sin snapshot.</summary>
    internal const int DiasRelleno = 7;

    /// <summary>Pase de EVENTOS: procesa el dia en curso (<paramref name="hoy"/>).</summary>
    public Task<int> GenerarEventosAsync(long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct = default) =>
        ProcesarDiaAsync(inst, hoy, ahora, cerrado: false, ct);

    /// <summary>
    /// Pase DIARIO. (1) Procesa el dia recien cerrado (hoy-1, siempre: el snapshot del pase de eventos quedo a media
    /// jornada) y rellena los dias cerrados de la ventana de <see cref="DiasRelleno"/> dias que aun no tengan snapshot,
    /// pasandolos por la MISMA logica de eventos del funcionario (la calculadora sigue siendo la unica fuente de verdad;
    /// la dedup <c>asist:...</c> evita duplicar). (2) Emite UNA notificacion por jefe con el conteo de excepciones NO
    /// justificadas de su equipo ese dia. Devuelve las notificaciones de jefatura creadas.
    /// </summary>
    public async Task<int> GenerarResumenJefaturaAsync(long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct = default)
    {
        await RellenarDiasCerradosAsync(inst, hoy, ahora, ct);
        var cerrado = hoy.AddDays(-1);

        // Arbol de unidades en memoria (misma tecnica que GeneradorDigest) para resolver el equipo = unidad + descendientes.
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst).ToListAsync(ct);
        var porId = unidades.ToDictionary(u => u.Id);
        foreach (var u in unidades) { u.Hijos.Clear(); u.Padre = null; }
        foreach (var u in unidades)
            if (u.PadreId is long p && porId.TryGetValue(p, out var padre)) { padre.Hijos.Add(u); u.Padre = padre; }

        var personas = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Estado == Dominio.Expediente.EstadoPersona.Activo && p.UnidadId != null)
            .Select(p => new { p.Id, UnidadId = p.UnidadId!.Value }).ToListAsync(ct);
        var personasPorUnidad = personas.GroupBy(p => p.UnidadId).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

        // Equipo por jefe (persona): personas de sus unidades y descendientes, sin el propio jefe.
        var equipos = new Dictionary<long, HashSet<long>>();
        foreach (var u in unidades.Where(u => u.Activo && u.JefaturaPersonaId != null))
        {
            var jefe = u.JefaturaPersonaId!.Value;
            if (!equipos.TryGetValue(jefe, out var set)) equipos[jefe] = set = [];
            foreach (var unidad in new[] { u }.Concat(u.Descendientes()))
                if (personasPorUnidad.TryGetValue(unidad.Id, out var ids)) set.UnionWith(ids);
            set.Remove(jefe);
        }
        if (equipos.Count == 0) return 0;

        var todos = equipos.Values.SelectMany(x => x).Distinct().ToList();
        var snapshots = (await dias.DeRangoAsync(inst, todos, cerrado, cerrado, ct)).ToDictionary(d => d.PersonaId);
        var fuera = (await db.Marcas.AsNoTracking()
            .Where(m => m.InstitucionId == inst && m.Fecha == cerrado && m.DentroDelSitio == false && todos.Contains(m.PersonaId))
            .Select(m => m.PersonaId).ToListAsync(ct))
            .GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());

        var espec = CatalogoTiposNotificacion.Para("asistencia_resumen_jefatura");
        var fecha = cerrado.ToString("yyyy-MM-dd");
        var creadas = 0;
        foreach (var (jefe, equipo) in equipos)
        {
            int tardias = 0, ausencias = 0, salidas = 0, fueraSitio = 0;
            foreach (var pid in equipo)
            {
                if (snapshots.TryGetValue(pid, out var d) && !d.Justificado)
                {
                    if (d.Estado is EstadoDia.Tardia or EstadoDia.TardiaYSalidaTemprana) tardias++;
                    if (d.Estado is EstadoDia.SalidaTemprana or EstadoDia.TardiaYSalidaTemprana) salidas++;
                    if (d.Estado == EstadoDia.AusenteInjustificado) ausencias++;
                }
                fueraSitio += fuera.GetValueOrDefault(pid);
            }
            var total = tardias + ausencias + salidas + fueraSitio;
            if (total == 0) continue;

            var partes = new List<string>();
            if (tardias > 0) partes.Add($"{tardias} {(tardias == 1 ? "tard\u00eda" : "tard\u00edas")}");
            if (ausencias > 0) partes.Add($"{ausencias} {(ausencias == 1 ? "ausencia injustificada" : "ausencias injustificadas")}");
            if (salidas > 0) partes.Add($"{salidas} {(salidas == 1 ? "salida temprana" : "salidas tempranas")}");
            if (fueraSitio > 0) partes.Add($"{fueraSitio} {(fueraSitio == 1 ? "marca fuera de sitio" : "marcas fuera de sitio")}");
            var cuerpo = $"Tu equipo registr\u00f3 {total} {(total == 1 ? "excepci\u00f3n" : "excepciones")} sin justificar el {cerrado:dd/MM/yyyy}: {string.Join(", ", partes)}.";

            var usuarios = await db.Usuarios.AsNoTracking().Where(u => u.PersonaId == jefe && u.InstitucionId == inst)
                .Select(u => u.Id).ToListAsync(ct);
            foreach (var uid in usuarios)
            {
                var n = new Notificacion
                {
                    InstitucionId = inst,
                    UsuarioId = uid,
                    Tipo = "asistencia_resumen_jefatura",
                    Severidad = espec?.Severidad ?? SeveridadNotificacion.Info,
                    Titulo = "Resumen de asistencia del equipo",
                    Cuerpo = cuerpo,
                    Ruta = "/asistencia/equipo",
                    EntidadTipo = null,
                    EntidadId = null,
                    ClaveDedup = $"asistdigest:{uid}:{fecha}",
                    Leida = false,
                    FechaCreacion = ahora,
                };
                if (await notificaciones.CrearSiAusenteAsync(inst, n, ct))
                {
                    creadas++;
                    if (espec is not null && espec.Canales.Count > 0) await entregas.EncolarAsync(inst, n.Id, espec.Canales, ct);
                }
            }
        }
        return creadas;
    }

    /// <summary>
    /// Procesa los dias CERRADOS de la ventana: el recien cerrado (hoy-1) siempre; los anteriores solo si no tienen
    /// snapshot para esa persona. Devuelve los avisos al funcionario creados.
    /// </summary>
    private async Task<int> RellenarDiasCerradosAsync(long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct)
    {
        var creadas = 0;
        for (var i = 1; i <= DiasRelleno; i++)
        {
            var fecha = hoy.AddDays(-i);
            creadas += await ProcesarDiaAsync(inst, fecha, ahora, cerrado: true, ct, soloSinSnapshot: i > 1);
        }
        return creadas;
    }

    private async Task<int> ProcesarDiaAsync(long inst, DateOnly hoy, DateTimeOffset ahora, bool cerrado, CancellationToken ct,
        bool soloSinSnapshot = false)
    {
        // Dia cerrado: ya paso toda la jornada, asi que la hora "actual" es el fin del dia (la salida faltante vence).
        var horaAhora = cerrado ? TimeOnly.MaxValue : TimeOnly.FromTimeSpan(ahora.ToOffset(OffsetCR).TimeOfDay);
        var creadas = 0;

        foreach (var personaId in await asignaciones.PersonasConJornadaAsync(inst, hoy, ct))
        {
            if (soloSinSnapshot && await dias.ObtenerAsync(inst, personaId, hoy, ct) is not null) continue;
            var res = (await calculadora.CalcularAsync(inst, personaId, hoy, hoy, ct)).FirstOrDefault();
            if (res is null) continue;

            await dias.UpsertAsync(inst, new DiaAsistencia
            {
                PersonaId = personaId, Fecha = hoy, Estado = res.Estado,
                HoraEntradaEfectiva = res.HoraEntradaEfectiva, HoraSalidaEfectiva = res.HoraSalidaEfectiva,
                MinutosTarde = res.MinutosTarde, MinutosSalidaTemprana = res.MinutosSalidaTemprana,
                Justificado = res.Justificado, Cobertura = res.Cobertura, Procesado = ahora,
            }, ct);

            var tipos = await TiposAplicablesAsync(inst, personaId, hoy, horaAhora, res, cerrado, ct);
            if (tipos.Count == 0) continue;

            var snapshot = await dias.ObtenerAsync(inst, personaId, hoy, ct);
            if (snapshot is null) continue;
            foreach (var (tipo, titulo, cuerpo) in tipos)
                creadas += await EmitirAsync(inst, tipo, titulo, cuerpo, snapshot.Id, personaId, hoy, ahora, ct);
        }
        return creadas;
    }

    private async Task<List<(string Tipo, string Titulo, string Cuerpo)>> TiposAplicablesAsync(
        long inst, long personaId, DateOnly hoy, TimeOnly horaAhora, ResultadoDia res, bool cerrado, CancellationToken ct)
    {
        var lista = new List<(string, string, string)>();

        if (res.Estado is EstadoDia.Tardia or EstadoDia.TardiaYSalidaTemprana && !res.Justificado)
            lista.Add(("asistencia_tardia", "Entrada tard\u00eda",
                $"Registraste tu entrada con {res.MinutosTarde} minutos de atraso. Puedes justificarla desde Mi asistencia."));
        if (res.Estado is EstadoDia.SalidaTemprana or EstadoDia.TardiaYSalidaTemprana && !res.Justificado)
            lista.Add(("asistencia_salida_temprana", "Salida anticipada",
                $"Registraste tu salida {res.MinutosSalidaTemprana} minutos antes de lo esperado. Puedes justificarla desde Mi asistencia."));
        // La ausencia solo se conoce con el dia CERRADO (hoy la calculadora devuelve EnCurso): la emite el pase DIARIO.
        var diaTxt = cerrado ? $"el {hoy:dd/MM/yyyy}" : "hoy";
        if (res.Estado == EstadoDia.AusenteInjustificado)
            lista.Add(("asistencia_ausencia_injustificada", "Ausencia sin justificar",
                $"No tienes marcas ni justificaci\u00f3n para {diaTxt}. Puedes justificar la ausencia desde Mi asistencia."));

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
                            $"A\u00fan no registras tu entrada de {diaTxt}. Si ya est\u00e1s laborando, m\u00e1rcala o solicita una correcci\u00f3n."));
                    if (sinSalida && res.SalidaEsperada is { } se && horaAhora > se.AddMinutes(jornada?.ToleranciaSalidaMinutos ?? 0))
                        lista.Add(("asistencia_marca_salida_faltante", "Marca de salida pendiente",
                            $"Tu jornada de {diaTxt} ya termin\u00f3 y no registras la salida. M\u00e1rcala o solicita una correcci\u00f3n."));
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
