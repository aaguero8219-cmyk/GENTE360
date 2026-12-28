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
        IReadOnlyList<SaldoSimDto> Saldo, IReadOnlyList<LineaSimDto> Lineas, bool JornadaConfirmada);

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
            // Misma logica de puntaje que el estudio real (PuntuacionCarrera, compartida). Los cursos se puntuan en el ORDEN de entrada (el estudio real
            // ordena por FechaInicio y luego Id): ese orden afecta el saldo de horas encadenado y el tope total de capacitacion.
            var calculadas = new List<LineaCalculo>();
            foreach (var g in grados)
                calculadas.Add(await PuntuacionCarrera.GradoAsync(reglas, hoy, 0, g.Nombre, g.Nivel, g.Origen, g.Requisito, ct));
            Dictionary<ModalidadCurso, decimal> saldos;
            try
            {
                var (lc, sd) = await PuntuacionCarrera.CursosAsync(db, reglas, inst, personaId, hoy, cursos.Select((c, i) => new CursoPuntuable(i, c.Nombre, c.Mod, c.Horas)), ct);
                calculadas.AddRange(lc);
                saldos = sd;
            }
            catch (ArgumentException ex) { return Results.Conflict(new { error = "La regla de puntaje vigente est\u00e1 incompleta: " + ex.Message }); }
            // Rige y vencimiento solo de lineas que puntuan (regla con a\u00f1os de vigencia).
            var lineas = calculadas.Select(l => new LineaSimDto(l.AtestadoTipo, l.Nombre, l.Puntos, l.HorasSobrantes, l.Causa,
                l.Puntos > 0m ? rige : null, l.Puntos > 0m && l.AniosVigencia > 0 ? CalculadoraFechasCarrera.UltimoDiaPago(rige, l.AniosVigencia) : null, l.Norma)).ToList();
            var saldoPorModalidad = cursos.Select(c => c.Mod).Distinct().ToDictionary(m => m, m => saldos.GetValueOrDefault(m));

            var valor = (await reglas.ValorPuntoVigenteAsync(hoy, ct))?.Monto ?? 0m;
            var nombramiento = await db.Nombramientos.AsNoTracking()
                .Where(n => n.InstitucionId == inst && n.PersonaId == personaId && n.VigenciaDesde <= hoy && (n.VigenciaHasta == null || n.VigenciaHasta > hoy))
                .OrderByDescending(n => n.VigenciaDesde).FirstOrDefaultAsync(ct);
            // Sin jornada confirmada el monto se muestra a tiempo completo, pero se ADVIERTE (JornadaConfirmada = false): es una simulacion.
            var confirmada = await ProporcionJornada.ResolverAsync(db, inst, nombramiento, ct);
            var proporcion = confirmada ?? 1m;

            var puntosTotal = lineas.Sum(l => l.Puntos);
            var conVencimiento = lineas.Where(l => l.Puntos > 0m && l.UltimoDiaPago is not null).Select(l => l.UltimoDiaPago!.Value).ToList();
            return Results.Ok(new SimulacionDto(true, true, AvisoNoEsReconocimiento, personaId, tipo.ToString(), recibo, puntosTotal, valor, proporcion,
                puntosTotal * valor * proporcion, puntosTotal > 0m ? rige : null, conVencimiento.Count > 0 ? conVencimiento.Min() : null,
                saldoPorModalidad.Select(kv => new SaldoSimDto(kv.Key.ToString(), kv.Value)).ToList(), lineas, confirmada is not null));
        }).RequireAuthorization();
    }
}
