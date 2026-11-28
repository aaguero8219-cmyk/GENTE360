using System.Globalization;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class AtestadoRepositorio(Gente360DbContext db) : IAtestadoRepositorio
{
    public async Task<bool> AgregarAsync<T>(long institucionId, long? usuarioId, T atestado, CancellationToken ct = default) where T : Atestado
    {
        if (!await db.Personas.AnyAsync(p => p.Id == atestado.PersonaId && p.InstitucionId == institucionId, ct)) return false;
        atestado.InstitucionId = institucionId;
        atestado.EstadoVerificacion = EstadoVerificacion.Pendiente; // nunca se acepta otro estado en el alta
        atestado.FechaCreacion = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Add(atestado);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = usuarioId,
            Accion = "atestado_alta",
            Entidad = typeof(T).Name.ToLowerInvariant(),
            EntidadId = atestado.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = $"{{\"personaId\":{atestado.PersonaId},\"estado\":\"Pendiente\"}}",
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<AtestadosPersona> ListarAsync(long institucionId, long personaId, CancellationToken ct = default) => new(
        await db.GradosAcademicos.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.Certificaciones.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.Capacitaciones.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.ExperienciasLaborales.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.Idiomas.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct));
}
