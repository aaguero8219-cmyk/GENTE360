using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class CondicionDiscapacidadRepositorio(Gente360DbContext db) : ICondicionDiscapacidadRepositorio
{
    public Task<CondicionDiscapacidad?> ObtenerDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        db.CondicionesDiscapacidad.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.PersonaId == personaId, ct);

    public async Task GuardarAsync(long institucionId, CondicionDiscapacidad c, long actorId, CancellationToken ct = default)
    {
        var ahora = DateTimeOffset.UtcNow;
        var actual = await db.CondicionesDiscapacidad
            .FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.PersonaId == c.PersonaId, ct);
        // La bitacora NO copia texto libre (descripcion/ajustes): es dato sensible y la bitacora tiene otra audiencia.
        string? anterior = actual is null ? null : System.Text.Json.JsonSerializer.Serialize(Resumen(actual));
        if (actual is null)
        {
            actual = new CondicionDiscapacidad
            {
                InstitucionId = institucionId, PersonaId = c.PersonaId, Confidencialidad = "confidencial",
                RegistradoPor = actorId, FechaRegistro = ahora,
            };
            db.CondicionesDiscapacidad.Add(actual);
        }
        actual.TieneDiscapacidad = c.TieneDiscapacidad;
        actual.Tipo = c.Tipo;
        actual.Descripcion = c.Descripcion;
        actual.AjustesRazonables = c.AjustesRazonables;
        actual.ActualizadoPor = actorId;
        actual.FechaActualizacion = ahora;
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = actorId,
            Accion = "discapacidad_actualizada",
            Entidad = "persona",
            EntidadId = c.PersonaId.ToString(CultureInfo.InvariantCulture),
            ValorAnterior = anterior,
            ValorNuevo = System.Text.Json.JsonSerializer.Serialize(Resumen(actual)),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct);
    }

    private static object Resumen(CondicionDiscapacidad x) => new { tieneDiscapacidad = x.TieneDiscapacidad, tipo = x.Tipo };
}
