using System.Globalization;
using Gente360.Dominio.Reclutamiento;

namespace Gente360.Infraestructura.Reclutamiento;

public sealed class ProcesadorSeleccion(ISeleccionReclutamientoRepositorio repo, TimeProvider tiempo) : IProcesadorSeleccion
{
    public async Task ProcesarAsync(string concurso, long institucionId, SeleccionadoRs dto, string jsonCrudo, CancellationToken ct)
    {
        var ahora = tiempo.GetUtcNow();
        var desierto = string.Equals(dto.Resultado, "desierto", StringComparison.OrdinalIgnoreCase);
        var existente = await repo.ObtenerAsync(institucionId, concurso, ct);

        // Reentrega de un resultado que RH ya trabajo (o ya desierto): se deja tal cual.
        if (existente is not null && existente.EstadoLocal != EstadoLocalSeleccion.Pendiente) return;

        var s = existente ?? new SeleccionReclutamiento { InstitucionId = institucionId, Concurso = concurso, Recibido = ahora };
        s.TipoConcurso = dto.TipoConcurso ?? "";
        s.Resultado = desierto ? ResultadoSeleccion.Desierto : ResultadoSeleccion.Adjudicado;
        s.EstadoLocal = desierto ? EstadoLocalSeleccion.Desierto : EstadoLocalSeleccion.Pendiente;
        s.FechaCierre = DateTimeOffset.TryParse(dto.FechaCierre, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var f) ? f : ahora;
        s.Motivo = dto.Motivo;
        s.PlazaCodigo = dto.Plaza?.Codigo ?? "";
        s.Cargo = dto.Plaza?.Cargo ?? "";
        s.IdCandidato = desierto ? null : dto.Persona?.IdCandidato;
        s.Identificacion = desierto ? null : dto.Persona?.Identificacion;
        s.NombreCandidato = desierto ? null : dto.Persona?.Nombre;
        s.Puntaje = desierto || dto.Puntaje is null ? null : (int)Math.Round(dto.Puntaje.Value, MidpointRounding.AwayFromZero);
        s.Payload = jsonCrudo;

        if (existente is null) await repo.AgregarAsync(s, ct);
        else await repo.ActualizarAsync(s, ct);
    }
}
