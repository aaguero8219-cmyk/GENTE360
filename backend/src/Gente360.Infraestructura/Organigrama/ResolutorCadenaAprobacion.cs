using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Infraestructura.Organigrama;

/// <summary>
/// Resuelve la cadena de aprobadores (R-21-5: la unidad del solicitante es Persona.UnidadId). Por cada nivel (su unidad y cada
/// ancestro, de la mas cercana a la raiz): jefatura vigente a la fecha + aprobadores designados de esa unidad; luego overlay de
/// delegacion/suplencia por titular. Reglas duras: nunca aprueba el propio solicitante (el paso se omite y se deja nota) y un
/// nivel sin nadie genera un paso "SinAprobador" con TieneHuecos (nunca una cadena vacia que parezca valida).
/// </summary>
public sealed class ResolutorCadenaAprobacion(IPersonaRepositorio personas, ICatalogoRepositorio catalogos,
    IJefaturaUnidadRepositorio jefaturas, IDelegacionRepositorio delegaciones, IAprobadorVacacionesRepositorio designados) : IResolutorCadenaAprobacion
{
    public const string RolJefatura = "Jefatura", RolDesignado = "Designado", RolSinAprobador = "SinAprobador";

    public async Task<CadenaAprobacionResuelta> ResolverAsync(long inst, string tramite, long solicitanteId, DateOnly fecha, CancellationToken ct)
    {
        tramite = (tramite ?? "").Trim().ToLowerInvariant();
        var pasos = new List<PasoCadenaResuelto>();
        var huecos = false;

        var persona = await personas.ObtenerAsync(inst, solicitanteId, ct);
        var arbol = await ArbolAsync(inst, ct);
        if (persona?.UnidadId is not { } unidadId || !arbol.TryGetValue(unidadId, out var unidad))
        {
            pasos.Add(new PasoCadenaResuelto(1, persona?.UnidadId, RolSinAprobador, null, null, false,
                "El solicitante no tiene una unidad organizativa v\u00e1lida; no es posible determinar aprobadores."));
            return new CadenaAprobacionResuelta(tramite, solicitanteId, fecha, pasos, true);
        }

        var vistos = new HashSet<long>(); // un mismo titular no aparece dos veces en la cadena
        var notasPendientes = new List<string>(); // saltos por auto-aprobacion, a adjuntar al siguiente paso
        foreach (var nivel in new[] { unidad }.Concat(unidad.Ancestros()))
        {
            var candidatos = new List<(string Rol, long Titular)>();
            if (await jefaturas.VigenteAsync(inst, nivel.Id, fecha, ct) is { } j) candidatos.Add((RolJefatura, j.PersonaId));
            foreach (var a in (await designados.ListarPorUnidadAsync(inst, nivel.Id, ct)).OrderBy(a => a.PersonaId))
                candidatos.Add((RolDesignado, a.PersonaId));

            if (candidatos.Count == 0)
            {
                huecos = true;
                pasos.Add(new PasoCadenaResuelto(pasos.Count + 1, nivel.Id, RolSinAprobador, null, null, false,
                    "La unidad no tiene jefatura vigente ni aprobador designado a la fecha."));
                continue;
            }

            foreach (var (rol, titular) in candidatos)
            {
                if (!vistos.Add(titular)) continue;
                if (titular == solicitanteId)
                {
                    notasPendientes.Add($"Se omiti\u00f3 el paso de la unidad {nivel.Id}: el titular es el propio solicitante.");
                    continue;
                }
                var (efectivo, suplente, nota) = await AplicarDelegacionAsync(inst, tramite, titular, fecha, ct);
                if (efectivo == solicitanteId)
                {
                    notasPendientes.Add($"Se omiti\u00f3 el paso de la unidad {nivel.Id}: el suplente es el propio solicitante.");
                    continue;
                }
                var notas = notasPendientes.Concat(nota is null ? [] : [nota]).ToList();
                notasPendientes.Clear();
                pasos.Add(new PasoCadenaResuelto(pasos.Count + 1, nivel.Id, rol, titular, efectivo, suplente,
                    notas.Count == 0 ? null : string.Join(" ", notas)));
            }
        }

        // Saltos sin paso posterior: si hay pasos se anexan al ultimo; si no quedo ninguno aprobador real, es un hueco explicito.
        if (notasPendientes.Count > 0)
        {
            var texto = string.Join(" ", notasPendientes);
            if (pasos.Count == 0 || pasos.All(p => p.Rol == RolSinAprobador))
            {
                huecos = true;
                pasos.Add(new PasoCadenaResuelto(pasos.Count + 1, null, RolSinAprobador, null, null, false,
                    texto + " No hay otro aprobador en la cadena."));
            }
            else
            {
                var ult = pasos[^1];
                pasos[^1] = ult with { Nota = ult.Nota is null ? texto : ult.Nota + " " + texto };
            }
        }
        return new CadenaAprobacionResuelta(tramite, solicitanteId, fecha, pasos, huecos);
    }

    /// <summary>Delegacion vigente aplicable al tramite (Todos, o PorTramite igual sin distinguir mayusculas); la especifica gana.</summary>
    private async Task<(long Efectivo, bool EsSuplente, string? Nota)> AplicarDelegacionAsync(long inst, string tramite, long titular, DateOnly fecha, CancellationToken ct)
    {
        var d = (await delegaciones.VigentesDeDeleganteAsync(inst, titular, fecha, ct))
            .Where(x => x.Alcance == AlcanceDelegacion.Todos
                || (x.Alcance == AlcanceDelegacion.PorTramite && string.Equals(x.TipoTramite?.Trim(), tramite, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.Alcance == AlcanceDelegacion.PorTramite).ThenBy(x => x.Id)
            .FirstOrDefault();
        return d is null ? (titular, false, null) : (d.PersonaSuplenteId, true, $"Suplencia vigente por {d.Motivo}.");
    }

    private async Task<Dictionary<long, Unidad>> ArbolAsync(long inst, CancellationToken ct)
    {
        var unidades = await catalogos.ListarAsync(inst, ct);
        var porId = unidades.ToDictionary(u => u.Id);
        foreach (var u in unidades) { u.Hijos.Clear(); u.Padre = null; }
        foreach (var u in unidades)
            if (u.PadreId is { } p && porId.TryGetValue(p, out var padre)) { padre.Hijos.Add(u); u.Padre = padre; }
        return porId;
    }
}
