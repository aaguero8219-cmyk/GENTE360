using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class DependienteFamiliarRepositorio(Gente360DbContext db) : IDependienteFamiliarRepositorio
{
    public async Task<IReadOnlyList<DependienteFamiliar>> ListarActivosAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        await db.DependientesFamiliares.AsNoTracking()
            .Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId && x.Activo)
            .OrderBy(x => x.Id).ToListAsync(ct);

    public async Task ReemplazarConjuntoAsync(long institucionId, long personaId, IReadOnlyList<DependienteFamiliar> nuevos, long actorId,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AplicarReemplazoAsync(db, institucionId, personaId, nuevos, actorId, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Marca la baja logica y agrega los nuevos + la bitacora al contexto SIN guardar: el llamador controla
    /// SaveChanges/transaccion (asi la materializacion al aprobar es atomica con el update de la persona).
    /// </summary>
    internal static async Task AplicarReemplazoAsync(Gente360DbContext db, long institucionId, long personaId,
        IReadOnlyList<DependienteFamiliar> nuevos, long actorId, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var activos = await db.DependientesFamiliares
            .Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId && x.Activo).ToListAsync(ct);
        foreach (var a in activos) { a.Activo = false; a.FechaBaja = ahora; }
        foreach (var n in nuevos)
        {
            n.InstitucionId = institucionId;
            n.PersonaId = personaId;
            n.Activo = true;
            n.FechaBaja = null;
            n.CreadoPor = actorId;
            n.FechaCreacion = ahora;
            db.DependientesFamiliares.Add(n);
        }
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = actorId,
            Accion = "dependientes_actualizados",
            Entidad = "persona",
            EntidadId = personaId.ToString(CultureInfo.InvariantCulture),
            ValorAnterior = System.Text.Json.JsonSerializer.Serialize(activos.Select(Resumen)),
            ValorNuevo = System.Text.Json.JsonSerializer.Serialize(nuevos.Select(Resumen)),
            Fecha = ahora,
        });
    }

    internal static object Resumen(DependienteFamiliar d) => new
    {
        nombre = d.Nombre, tipoIdentificacion = d.TipoIdentificacion, numeroIdentificacion = d.NumeroIdentificacion,
        parentesco = d.Parentesco, fechaNacimiento = d.FechaNacimiento, esCargaFamiliar = d.EsCargaFamiliar,
        tieneDiscapacidad = d.TieneDiscapacidad,
    };
}
