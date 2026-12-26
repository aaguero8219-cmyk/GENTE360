using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Simulador de puntos de Carrera Profesional (Inc 27, Task 24). POST /carrera/simular: estima puntos, saldo de horas, rige y vencimiento de
/// cursos y grados HIPOTETICOS. NO persiste nada (solo lee reglas, valor del punto, saldo y jornada) y NO es un reconocimiento: la respuesta lo dice
/// de forma explicita (EsSimulacion/NoEsReconocimiento + Aviso). Reusa las mismas calculadoras y el mismo mapeo de nivel que el estudio real
/// (CalculadoraPuntosCursos/Grados, EvaluadorRequisitos.NivelGradoDesdeNombre, CalculadoraFechasCarrera), con el tope total de capacitacion y el saldo
/// de horas encadenado por modalidad igual que EstudioCarrera. No aplica el semaforo de requisitos ni el control de salario global.
/// Autorizacion espejo de /me/carrera: lo propio (sin PersonaId o el de su propio enlace) no exige permiso extra; simular a otra persona exige carrera.ver y alcance (fuera = 404).
/// </summary>
public static class CarreraSimuladorEndpoints
{
    public sealed record CursoSimDto(string? Modalidad, decimal Horas, string? Nombre);
    public sealed record GradoSimDto(string? Nivel, string? Origen, bool? EsRequisitoDelPuesto, string? Nombre);
    public sealed record SimularDto(long? PersonaId, string? Tipo, DateOnly? FechaRecibo, List<CursoSimDto>? Cursos, List<GradoSimDto>? Grados);

    public sealed record LineaSimDto(string AtestadoTipo, string Nombre, decimal Puntos, decimal HorasSobrantes, string? Causa, DateOnly? Rige, DateOnly? UltimoDiaPago, string? Norma);
    public sealed record SaldoSimDto(string Modalidad, decimal HorasSobrantes);
    public sealed record SimulacionDto(bool EsSimulacion, bool NoEsReconocimiento, string Aviso, long PersonaId, string Tipo, DateOnly FechaRecibo,
        decimal Puntos, decimal ValorPunto, decimal Proporcion, decimal MontoReferenciaMensual, DateOnly? Rige, DateOnly? Vencimiento,
        IReadOnlyList<SaldoSimDto> Saldo, IReadOnlyList<LineaSimDto> Lineas);

    private const int MaxItems = 50;
    private const decimal MaxHoras = 10_000m;
    public const string AvisoNoEsReconocimiento =
        "Esta es solo una simulaci\u00f3n: NO es un reconocimiento, no se guard\u00f3 nada y no obliga a la Instituci\u00f3n. Los puntos definitivos los fija la resoluci\u00f3n de la solicitud, previo estudio de requisitos.";

    public static void MapCarreraSimulador(this IEndpointRouteBuilder app)
    {
        app.MapPost("/carrera/simular", async (SimularDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, Gente360DbContext db,
            IReglasCarrera reglas, IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);

            long personaId;
            if (dto?.PersonaId is { } otra && otra != actor.PersonaId)
            {
                if (!http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, CarreraConfiguracionEndpoints.Recurso, "ver"))
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, otra, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
                    || await personas.ObtenerAsync(inst, otra, ct) is null) return Results.NotFound();
                personaId = otra;
            }
            else if (actor.PersonaId is { } propia) personaId = propia;
            else return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });

            // Validacion de la entrada (antes de leer nada).
            var tipo = TipoSolicitud.Ajuste;
            if (!string.IsNullOrWhiteSpace(dto?.Tipo) && (!Enum.TryParse(dto.Tipo, true, out tipo) || tipo is not (TipoSolicitud.Ingreso or TipoSolicitud.Ajuste)))
                return CatalogosEndpoints.Invalido("tipo", "El tipo debe ser Ingreso o Ajuste.");
            var cursosIn = dto?.Cursos ?? [];
            var gradosIn = dto?.Grados ?? [];
            if (cursosIn.Count == 0 && gradosIn.Count == 0)
                return CatalogosEndpoints.Invalido("atestados", "Indique al menos un curso o un grado para simular.");
            if (cursosIn.Count > MaxItems || gradosIn.Count > MaxItems)
                return CatalogosEndpoints.Invalido("atestados", $"M\u00e1ximo {MaxItems} cursos y {MaxItems} grados por simulaci\u00f3n.");
            var cursos = new List<(ModalidadCurso Mod, decimal Horas, string Nombre)>();
            foreach (var c in cursosIn)
            {
                if (!Enum.TryParse<ModalidadCurso>(c.Modalidad, true, out var mod) || !Enum.IsDefined(mod))
                    return CatalogosEndpoints.Invalido("modalidad", "La modalidad del curso debe ser Aprovechamiento o Participacion.");
                if (c.Horas <= 0m || c.Horas > MaxHoras)
                    return CatalogosEndpoints.Invalido("horas", $"Las horas del curso deben estar entre 0 y {MaxHoras:0}.");
                cursos.Add((mod, c.Horas, string.IsNullOrWhiteSpace(c.Nombre) ? $"Curso de {mod}" : c.Nombre.Trim()));
            }
            var grados = new List<(NivelGrado Nivel, OrigenLicenciatura? Origen, bool Requisito, string Nombre)>();
            foreach (var g in gradosIn)
            {
                // Mismo mapeo nombre de nivel -> NivelGrado que el estudio real (EvaluadorRequisitos).
                if (EvaluadorRequisitos.NivelGradoDesdeNombre(g.Nivel) is not { } nivel)
                    return CatalogosEndpoints.Invalido("nivel", "El nivel del grado no otorga puntos de carrera (use Bachillerato, Licenciatura, Especialidad, Maestr\u00eda o Doctorado).");
                OrigenLicenciatura? origen = null;
                if (!string.IsNullOrWhiteSpace(g.Origen))
                {
                    if (!Enum.TryParse<OrigenLicenciatura>(g.Origen, true, out var o) || !Enum.IsDefined(o))
                        return CatalogosEndpoints.Invalido("origen", "El origen de la licenciatura debe ser DerivaDelBachillerato o Independiente.");
                    origen = o;
                }
                if (nivel == NivelGrado.Licenciatura && origen is null)
                    return CatalogosEndpoints.Invalido("origen", "La licenciatura exige indicar su origen (deriva del bachillerato o independiente).");
                grados.Add((nivel, origen, g.EsRequisitoDelPuesto ?? false, string.IsNullOrWhiteSpace(g.Nombre) ? $"Grado de {nivel}" : g.Nombre.Trim()));
            }

            var hoy = reloj.HoyCR();
            var recibo = dto?.FechaRecibo ?? hoy;
            var rige = tipo == TipoSolicitud.Ajuste ? CalculadoraFechasCarrera.RigeAjuste(recibo) : CalculadoraFechasCarrera.RigeIngreso(recibo);
            var lineas = new List<LineaSimDto>();
            var saldoPorModalidad = new Dictionary<ModalidadCurso, decimal>();

            foreach (var g in grados)
            {
                var regla = await reglas.VigenteParaAsync(CalculadoraPuntosGrados.TipoAtestadoPara(g.Nivel, g.Origen), hoy, ct);
                if (g.Requisito)
                {
                    var ex = CalculadoraPuntosGrados.Calcular(g.Nivel, g.Origen, true, new ReglaCarrera());
                    lineas.Add(new("GradoAcademico", g.Nombre, ex.Puntos, 0m, ex.Causa, null, null, null));
                    continue;
                }
                if (regla is null) { lineas.Add(new("GradoAcademico", g.Nombre, 0m, 0m, "No hay una regla de puntaje vigente para este nivel.", null, null, null)); continue; }
                try
                {
                    var r = CalculadoraPuntosGrados.Calcular(g.Nivel, g.Origen, false, regla);
                    lineas.Add(new("GradoAcademico", g.Nombre, r.Puntos, 0m, r.Causa, rige, Vence(rige, regla), regla.Norma));
                }
                catch (ArgumentException ex) { lineas.Add(new("GradoAcademico", g.Nombre, 0m, 0m, ex.Message, null, null, null)); }
            }

            // Cursos: saldo de horas persistido encadenado por modalidad y tope total de capacitacion, igual que EstudioCarrera.
            var saldos = (await db.SaldosHorasCarrera.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == personaId).ToListAsync(ct))
                .GroupBy(s => s.Modalidad).ToDictionary(x => x.Key, x => x.Sum(s => s.HorasDisponibles));
            var existenteCap = await db.Reconocimientos.AsNoTracking()
                .Where(r => r.InstitucionId == inst && r.PersonaId == personaId && r.Estado == EstadoReconocimiento.Vigente && r.AtestadoTipo == "Capacitacion")
                .SumAsync(r => (decimal?)r.Puntos, ct) ?? 0m;
            var acumuladoCap = 0m;
            foreach (var c in cursos)
            {
                var regla = await reglas.VigenteParaAsync(c.Mod.ToString(), hoy, ct);
                if (regla is null) { lineas.Add(new("Capacitacion", c.Nombre, 0m, 0m, "No hay una regla de puntaje vigente para esta modalidad.", null, null, null)); continue; }
                try
                {
                    var r = CalculadoraPuntosCursos.Calcular(c.Mod, c.Horas, saldos.GetValueOrDefault(c.Mod), regla);
                    var puntos = r.Puntos;
                    string? causa = null;
                    if (regla.TopeTotalCapacitacion is { } tope)
                    {
                        var disponible = Math.Max(0m, tope - existenteCap - acumuladoCap);
                        if (puntos > disponible) { puntos = disponible; causa = $"Se aplic\u00f3 el tope total de capacitaci\u00f3n ({tope} puntos)."; }
                    }
                    acumuladoCap += puntos;
                    saldos[c.Mod] = r.HorasSobrantes;
                    saldoPorModalidad[c.Mod] = r.HorasSobrantes;
                    lineas.Add(new("Capacitacion", c.Nombre, puntos, r.HorasSobrantes, causa, puntos > 0m ? rige : null, puntos > 0m ? Vence(rige, regla) : null, regla.Norma));
                }
                catch (ArgumentException ex) { lineas.Add(new("Capacitacion", c.Nombre, 0m, 0m, ex.Message, null, null, null)); }
            }

            var valor = (await reglas.ValorPuntoVigenteAsync(hoy, ct))?.Monto ?? 0m;
            decimal proporcion = 1m;
            var nombramiento = await db.Nombramientos.AsNoTracking()
                .Where(n => n.InstitucionId == inst && n.PersonaId == personaId && n.VigenciaDesde <= hoy && (n.VigenciaHasta == null || n.VigenciaHasta > hoy))
                .OrderByDescending(n => n.VigenciaDesde).FirstOrDefaultAsync(ct);
            if (nombramiento?.JornadaId is { } jId)
                proporcion = await db.Jornadas.AsNoTracking().Where(j => j.InstitucionId == inst && j.Id == jId).Select(j => (decimal?)j.Proporcion).FirstOrDefaultAsync(ct) ?? 1m;

            var puntosTotal = lineas.Sum(l => l.Puntos);
            var conVencimiento = lineas.Where(l => l.Puntos > 0m && l.UltimoDiaPago is not null).Select(l => l.UltimoDiaPago!.Value).ToList();
            return Results.Ok(new SimulacionDto(true, true, AvisoNoEsReconocimiento, personaId, tipo.ToString(), recibo, puntosTotal, valor, proporcion,
                puntosTotal * valor * proporcion, puntosTotal > 0m ? rige : null, conVencimiento.Count > 0 ? conVencimiento.Min() : null,
                saldoPorModalidad.Select(kv => new SaldoSimDto(kv.Key.ToString(), kv.Value)).ToList(), lineas));
        }).RequireAuthorization();
    }

    private static DateOnly? Vence(DateOnly rige, ReglaCarrera regla) =>
        regla.AniosVigencia > 0 ? CalculadoraFechasCarrera.UltimoDiaPago(rige, regla.AniosVigencia) : null;
}
