using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.HorasExtra;

public sealed class SolicitudHoraExtraRepositorio(
    Gente360DbContext db, IReloj reloj, IParametrosHoraExtraRepositorio parametros, ICadenaHorasExtraRepositorio cadenas,
    INombramientoRepositorio nombramientos, IFeriadoRepositorio feriados, IAsignacionJornadaRepositorio asignaciones,
    IJornadaRepositorio jornadas) : ISolicitudHoraExtraRepositorio
{
    /// <summary>Resultado de resolver (sin persistir) el calculo por linea: nombramiento, salario, parametros y detalles.</summary>
    private sealed record Calculo(Nombramiento Nom, decimal Monto, ParametrosHoraExtra Par, List<DetalleHoraExtra> Detalles);

    /// <summary>
    /// Validaciones y calculo por linea compartidos por CrearAsync y EstimarAsync (misma logica, una sola formula).
    /// No escribe nada: solo lee.
    /// </summary>
    private async Task<(ResultadoCrearHE Resultado, Calculo? Calculo)> CalcularAsync(long inst, long personaId,
        IReadOnlyList<LineaAlta> lineas, CancellationToken ct)
    {
        if (lineas.Count == 0) return (ResultadoCrearHE.SinLineas, null);
        var hoy = reloj.HoyCR();
        if (lineas.Any(l => l.Fecha < hoy)) return (ResultadoCrearHE.FechaPasada, null);
        if (lineas.Select(l => l.Fecha).Distinct().Count() != lineas.Count) return (ResultadoCrearHE.FechaRepetida, null);
        if (!await db.Personas.AsNoTracking().AnyAsync(p => p.InstitucionId == inst && p.Id == personaId, ct))
            return (ResultadoCrearHE.PersonaInexistente, null);

        // Salario y unidad: snapshot del nombramiento vigente hoy (la plaza porta el monto base).
        var nom = await nombramientos.VigenteEnAsync(inst, personaId, hoy, ct);
        decimal? monto = nom?.PlazaId is { } plazaId
            ? await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst && p.Id == plazaId)
                .Select(p => p.MontoBase).FirstOrDefaultAsync(ct)
            : null;
        if (nom is null || monto is not > 0m) return (ResultadoCrearHE.SinSalarioBase, null);

        var par = await parametros.ObtenerOEfimeroAsync(inst, ct);

        // Horario por dia de la semana de la jornada vigente (sin jornada: se asume L-V laborable, sin horas conocidas).
        var diasJornada = new Dictionary<DiaSemana, JornadaDia>();
        var asig = await asignaciones.VigenteAsync(inst, personaId, hoy, ct);
        if (asig is not null)
            foreach (var d in await jornadas.DiasAsync(inst, asig.JornadaId, ct)) diasJornada[d.DiaSemana] = d;
        var tieneJornada = diasJornada.Count > 0;
        var holidays = await feriados.FechasActivasAsync(inst, lineas.Min(l => l.Fecha.Year), lineas.Max(l => l.Fecha.Year), ct);

        var detalles = new List<DetalleHoraExtra>();
        foreach (var l in lineas.OrderBy(x => x.Fecha))
        {
            var ds = (DiaSemana)(l.Fecha.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)l.Fecha.DayOfWeek);
            var dia = diasJornada.GetValueOrDefault(ds);
            var laborable = tieneJornada ? dia is { EsLaborable: true } : ds <= DiaSemana.Viernes;
            var tipo = holidays.Contains(l.Fecha) || !laborable ? TipoHoraExtra.FeriadoDescanso : TipoHoraExtra.Ordinaria;
            var factor = tipo == TipoHoraExtra.Ordinaria ? par.FactorOrdinaria : par.FactorFeriadoDescanso;
            var horasJornada = dia is { EsLaborable: true } ? HorasLaborables(dia) : 0m;
            detalles.Add(new DetalleHoraExtra
            {
                InstitucionId = inst, Fecha = l.Fecha, Horas = l.Horas, Tipo = tipo, FactorAplicado = factor,
                CostoEstimado = CalculadoraHoraExtra.Costo(monto.Value, par.DivisorHoras, factor, l.Horas),
                ExcedeTope = horasJornada + l.Horas > par.TopeHorasDia,
            });
        }
        return (ResultadoCrearHE.Creada, new Calculo(nom, monto.Value, par, detalles));
    }

    public async Task<EstimacionHE> EstimarAsync(long inst, long personaId, IReadOnlyList<LineaAlta> lineas, CancellationToken ct = default)
    {
        var (res, calc) = await CalcularAsync(inst, personaId, lineas, ct);
        if (calc is null) return new EstimacionHE(res, [], 0m, 0m);
        return new EstimacionHE(res,
            calc.Detalles.Select(d => new LineaEstimadaHE(d.Fecha, d.Horas, d.Tipo, d.FactorAplicado, d.CostoEstimado, d.ExcedeTope)).ToList(),
            calc.Detalles.Sum(x => x.Horas), calc.Detalles.Sum(x => x.CostoEstimado));
    }

    public async Task<(ResultadoCrearHE Resultado, long? Id)> CrearAsync(long inst, long personaId, long proponentePersonaId,
        string justificacion, IReadOnlyList<LineaAlta> lineas, long usuarioId, CancellationToken ct = default)
    {
        var (res, calc) = await CalcularAsync(inst, personaId, lineas, ct);
        if (calc is null) return (res, null);
        var (nom, monto, par, detalles) = calc;

        var solicitud = new SolicitudHoraExtra
        {
            InstitucionId = inst, PersonaId = personaId, UnidadId = nom.UnidadId, ProponentePersonaId = proponentePersonaId,
            Justificacion = justificacion, SalarioBaseSnapshot = monto, DivisorSnapshot = par.DivisorHoras,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        solicitud.TotalHoras = detalles.Sum(x => x.Horas);
        solicitud.CostoEstimadoTotal = detalles.Sum(x => x.CostoEstimado);

        // Snapshot de la cadena. Sin cadena, inactiva o sin pasos: nace Aprobada (sin filas de aprobacion).
        IReadOnlyList<PasoAprobacionHorasExtra> pasos = [];
        if (par.TipoAprobacionId is { } tid && await cadenas.ObtenerAsync(inst, tid, ct) is { Tipo.Activo: true } c)
            pasos = c.Pasos;
        solicitud.Estado = pasos.Count > 0 ? EstadoSolicitudHoraExtra.EnAprobacion : EstadoSolicitudHoraExtra.Aprobada;
        solicitud.NivelActual = pasos.Count > 0 ? 1 : 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesHoraExtra.Add(solicitud);
        await db.SaveChangesAsync(ct);
        foreach (var d in detalles) d.SolicitudId = solicitud.Id;
        db.DetallesHoraExtra.AddRange(detalles);
        db.AprobacionesHoraExtra.AddRange(pasos.Select(p => new AprobacionHoraExtra
        {
            InstitucionId = inst, SolicitudId = solicitud.Id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = EstadoPasoAprobacionHE.Pendiente,
        }));
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, UsuarioId = usuarioId, Accion = "solicitud_hora_extra_alta",
            Entidad = nameof(SolicitudHoraExtra).ToLowerInvariant(),
            EntidadId = solicitud.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new
            {
                personaId, proponentePersonaId, estado = solicitud.Estado.ToString(), totalHoras = solicitud.TotalHoras,
                costoEstimadoTotal = solicitud.CostoEstimadoTotal, lineas = detalles.Count, pasos = pasos.Count,
            }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (ResultadoCrearHE.Creada, solicitud.Id);
    }

    /// <summary>Horas de la jornada del dia: salida - entrada - almuerzo (si hay).</summary>
    private static decimal HorasLaborables(JornadaDia d)
    {
        var total = (decimal)(d.HoraSalida - d.HoraEntrada).TotalHours;
        if (d.InicioAlmuerzo is { } i && d.FinAlmuerzo is { } f && f > i) total -= (decimal)(f - i).TotalHours;
        return Math.Max(total, 0m);
    }

    public async Task<SolicitudHoraExtraDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var cab = await db.SolicitudesHoraExtra.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (cab is null) return null;
        var lineas = await db.DetallesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id).OrderBy(x => x.Fecha).ToListAsync(ct);
        var cadena = await db.AprobacionesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id).OrderBy(x => x.Orden).ThenBy(x => x.Id).ToListAsync(ct);
        return new SolicitudHoraExtraDetalle(cab, lineas, cadena);
    }

    public async Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorProponenteAsync(long inst, long proponentePersonaId,
        EstadoSolicitudHoraExtra? estado = null, CancellationToken ct = default) =>
        await db.SolicitudesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.ProponentePersonaId == proponentePersonaId && (estado == null || x.Estado == estado))
            .OrderByDescending(x => x.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudHoraExtra>> ListarPorInstitucionAsync(long inst, EstadoSolicitudHoraExtra? estado, CancellationToken ct = default) =>
        await db.SolicitudesHoraExtra.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (estado == null || x.Estado == estado))
            .OrderByDescending(x => x.Id).ToListAsync(ct);

    public async Task<(IReadOnlyList<ItemBandejaHE> Items, int Total)> BandejaAsync(
        long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken ct = default)
    {
        if (!todas && personaAprobadoraId is null) return ([], 0);
        var consulta =
            from s in db.SolicitudesHoraExtra.AsNoTracking()
            join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
            where s.InstitucionId == inst && p.InstitucionId == inst
                  && s.Estado == EstadoSolicitudHoraExtra.EnAprobacion
                  && (todas || db.AprobacionesHoraExtra.Any(a => a.InstitucionId == inst && a.SolicitudId == s.Id
                        && a.Orden == s.NivelActual && a.AprobadorPersonaId == personaAprobadoraId!.Value
                        && a.Estado == EstadoPasoAprobacionHE.Pendiente))
            orderby s.FechaCreacion, s.Id
            select new
            {
                s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, s.UnidadId,
                s.TotalHoras, s.CostoEstimadoTotal, s.NivelActual, s.FechaCreacion,
            };
        var total = await consulta.CountAsync(ct);
        var filas = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        var items = filas.Select(f => new ItemBandejaHE(f.Id, f.PersonaId,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))),
            f.UnidadId, f.TotalHoras, f.CostoEstimadoTotal, f.NivelActual, f.FechaCreacion)).ToList();
        return (items, total);
    }

    public async Task<ResumenHE> ResumenAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        var filas = await (
            from l in db.DetallesHoraExtra.AsNoTracking()
            join s in db.SolicitudesHoraExtra.AsNoTracking() on l.SolicitudId equals s.Id
            where l.InstitucionId == inst && s.InstitucionId == inst
                  && s.Estado == EstadoSolicitudHoraExtra.Aprobada && l.Fecha >= desde && l.Fecha <= hasta
            group l by new { s.PersonaId, s.UnidadId } into g
            select new { g.Key.PersonaId, g.Key.UnidadId, Horas = g.Sum(x => x.Horas), Costo = g.Sum(x => x.CostoEstimado) }
        ).ToListAsync(ct);

        var personaIds = filas.Select(f => f.PersonaId).Distinct().ToList();
        var personas = await db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && personaIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido }).ToListAsync(ct);
        var nombres = personas.ToDictionary(p => p.Id, p =>
            string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))));

        var unidadIds = filas.Where(f => f.UnidadId is not null).Select(f => f.UnidadId!.Value).Distinct().ToList();
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst && unidadIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);

        var porPersona = filas
            .Select(f => new ResumenPersonaHE(f.PersonaId, nombres.GetValueOrDefault(f.PersonaId, ""), f.UnidadId, f.Horas, f.Costo))
            .OrderBy(x => x.PersonaNombre).ThenBy(x => x.PersonaId).ToList();
        var porUnidad = filas.GroupBy(f => f.UnidadId)
            .Select(g => new ResumenUnidadHE(g.Key, g.Key is { } u ? unidades.GetValueOrDefault(u) : null, g.Sum(x => x.Horas), g.Sum(x => x.Costo)))
            .OrderBy(x => x.UnidadNombre).ThenBy(x => x.UnidadId).ToList();
        return new ResumenHE(porPersona, porUnidad);
    }

    /// <summary>
    /// Lee la solicitud con bloqueo de fila (FOR UPDATE) dentro de la transaccion en curso: una cancelacion concurrente
    /// serializa y al continuar se ve el estado real, de modo que no se resucita una solicitud ya resuelta.
    /// </summary>
    private async Task<SolicitudHoraExtra?> BloquearAsync(long inst, long id, CancellationToken ct) =>
        (await db.SolicitudesHoraExtra
            .FromSqlInterpolated($"SELECT * FROM solicitud_hora_extra WHERE institucion_id = {inst} AND id = {id} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();

    public async Task<ResultadoResolucionHE> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await BloquearAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionHE.NoEncontrada;
        if (sol.Estado != EstadoSolicitudHoraExtra.EnAprobacion) return ResultadoResolucionHE.EstadoInvalido;

        var cadena = await db.AprobacionesHoraExtra.Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        var paso = PasoAMarcar(cadena, sol, personaAprobadoraId);
        if (paso is null) return ResultadoResolucionHE.NoEsAprobador;

        var ahora = DateTimeOffset.UtcNow;
        paso.Estado = EstadoPasoAprobacionHE.Aprobado;
        paso.ResueltoPor = usuarioId;
        paso.Fecha = ahora;
        var siguientes = cadena.Where(c => c.Orden > sol.NivelActual).Select(c => c.Orden).ToList();
        if (siguientes.Count > 0)
        {
            sol.NivelActual = siguientes.Min();
            Registrar(inst, id, "solicitud_hora_extra_nivel_aprobado", usuarioId, new { nivel = paso.Orden, nivelActual = sol.NivelActual });
        }
        else
        {
            sol.Estado = EstadoSolicitudHoraExtra.Aprobada;
            sol.ResueltoPor = usuarioId;
            sol.FechaResolucion = ahora;
            Registrar(inst, id, "solicitud_hora_extra_aprobada", usuarioId, new { estado = "Aprobada", nivel = paso.Orden });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionHE.Resuelta;
    }

    public async Task<ResultadoResolucionHE> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await BloquearAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionHE.NoEncontrada;
        if (sol.Estado != EstadoSolicitudHoraExtra.EnAprobacion) return ResultadoResolucionHE.EstadoInvalido;

        var cadena = await db.AprobacionesHoraExtra.Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        var paso = PasoAMarcar(cadena, sol, personaAprobadoraId);
        if (paso is null) return ResultadoResolucionHE.NoEsAprobador;

        var ahora = DateTimeOffset.UtcNow;
        paso.Estado = EstadoPasoAprobacionHE.Rechazado;
        paso.ResueltoPor = usuarioId;
        paso.Fecha = ahora;
        paso.Motivo = motivo;
        sol.Estado = EstadoSolicitudHoraExtra.Rechazada;
        sol.MotivoRechazo = motivo;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = ahora;
        Registrar(inst, id, "solicitud_hora_extra_rechazada", usuarioId, new { estado = "Rechazada", nivel = paso.Orden, motivo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionHE.Resuelta;
    }

    public async Task<ResultadoResolucionHE> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.SolicitudesHoraExtra.AnyAsync(x => x.InstitucionId == inst && x.Id == id, ct))
            return ResultadoResolucionHE.NoEncontrada;
        var ahora = DateTimeOffset.UtcNow;
        var n = await db.SolicitudesHoraExtra
            .Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoSolicitudHoraExtra.EnAprobacion)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Estado, EstadoSolicitudHoraExtra.Cancelada)
                .SetProperty(x => x.ResueltoPor, usuarioId)
                .SetProperty(x => x.FechaResolucion, ahora), ct);
        if (n == 0) return ResultadoResolucionHE.EstadoInvalido;
        Registrar(inst, id, "solicitud_hora_extra_cancelada", usuarioId, new { estado = EstadoSolicitudHoraExtra.Cancelada.ToString() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionHE.Resuelta;
    }

    /// <summary>
    /// El paso Pendiente del nivel actual de la propia persona aprobadora. Separacion de deberes: el proponente
    /// nunca resuelve su propia solicitud.
    /// </summary>
    private static AprobacionHoraExtra? PasoAMarcar(IReadOnlyList<AprobacionHoraExtra> cadena, SolicitudHoraExtra sol, long? personaAprobadoraId)
    {
        if (personaAprobadoraId is not { } pid || pid == sol.ProponentePersonaId) return null;
        return cadena.FirstOrDefault(c => c.Orden == sol.NivelActual && c.AprobadorPersonaId == pid && c.Estado == EstadoPasoAprobacionHE.Pendiente);
    }

    private void Registrar(long inst, long id, string accion, long? usuarioId, object valor) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(SolicitudHoraExtra).ToLowerInvariant(),
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(valor),
        Fecha = DateTimeOffset.UtcNow,
    });
}
