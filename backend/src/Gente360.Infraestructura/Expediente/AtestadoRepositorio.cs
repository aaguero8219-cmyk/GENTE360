using System.Globalization;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class AtestadoRepositorio(Gente360DbContext db) : IAtestadoRepositorio
{
    public async Task<ResultadoAtestado> AgregarAsync<T>(long institucionId, long? usuarioId, T atestado, CancellationToken ct = default) where T : Atestado
    {
        if (!await db.Personas.AnyAsync(p => p.Id == atestado.PersonaId && p.InstitucionId == institucionId, ct)) return ResultadoAtestado.PersonaInexistente;
        if (atestado is GradoAcademico g
            && (!await db.NivelesAcademicos.AnyAsync(n => n.Id == g.NivelAcademicoId, ct)
                || !await db.InstitucionesEducativas.AnyAsync(i => i.Id == g.InstitucionEducativaId, ct)
                || (g.PaisId is { } pid && !await db.Paises.AnyAsync(p => p.Id == pid, ct))))
            return ResultadoAtestado.CatalogoInvalido;
        atestado.InstitucionId = institucionId;
        atestado.EstadoVerificacion = EstadoVerificacion.Pendiente; // nunca se acepta otro estado en el alta
        atestado.FechaCreacion = DateTimeOffset.UtcNow;
        atestado.CreadoPor = usuarioId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Add(atestado);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = usuarioId,
            Accion = "atestado_alta",
            Entidad = atestado.GetType().Name.ToLowerInvariant(),
            EntidadId = atestado.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = $"{{\"personaId\":{atestado.PersonaId},\"estado\":\"Pendiente\"}}",
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoAtestado.Creado;
    }

    public async Task<Atestado?> ObtenerAsync(long institucionId, string tipo, long id, CancellationToken ct = default) => tipo.ToLowerInvariant() switch
    {
        "grados" => await db.GradosAcademicos.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct),
        "certificaciones" => await db.Certificaciones.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct),
        "capacitaciones" => await db.Capacitaciones.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct),
        "experiencias" => await db.ExperienciasLaborales.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct),
        "idiomas" => await db.Idiomas.FirstOrDefaultAsync(x => x.InstitucionId == institucionId && x.Id == id, ct),
        _ => null,
    };

    public async Task<bool> CatalogoValidoAsync(Atestado atestado, CancellationToken ct = default) =>
        atestado is not GradoAcademico g
        || (await db.NivelesAcademicos.AnyAsync(n => n.Id == g.NivelAcademicoId, ct)
            && await db.InstitucionesEducativas.AnyAsync(i => i.Id == g.InstitucionEducativaId, ct)
            && (g.PaisId is not { } pid || await db.Paises.AnyAsync(p => p.Id == pid, ct)));

    public async Task ActualizarAsync(Atestado atestado, string accion, long? usuarioId, string? valorNuevo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = atestado.InstitucionId,
            UsuarioId = usuarioId,
            Accion = accion,
            Entidad = atestado.GetType().Name.ToLowerInvariant(),
            EntidadId = atestado.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = valorNuevo,
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<AtestadosPersona> ListarAsync(long institucionId, long personaId, CancellationToken ct = default) => new(
        await db.GradosAcademicos.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.Certificaciones.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.Capacitaciones.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.ExperienciasLaborales.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct),
        await db.Idiomas.AsNoTracking().Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).OrderBy(x => x.Id).ToListAsync(ct));
}
