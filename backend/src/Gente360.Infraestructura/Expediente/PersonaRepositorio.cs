using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Expediente;

public sealed class PersonaRepositorio(Gente360DbContext db) : IPersonaRepositorio
{
    public async Task<PaginaPersonas> BuscarAsync(long institucionId, FiltroPersonas f, CancellationToken ct = default)
    {
        var q = db.Personas.AsNoTracking().Where(p => p.InstitucionId == institucionId);
        if (f.Estado is { } estado) q = q.Where(p => p.Estado == estado);
        if (f.UnidadId is { } unidad) q = q.Where(p => p.UnidadId == unidad);

        // Cada palabra debe aparecer en nombre, apellidos o identificacion. Siempre parametrizado (ILIKE con escape).
        foreach (var palabra in (f.Texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var patron = "%" + palabra.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(p => EF.Functions.ILike(p.Nombre, patron, "\\")
                || EF.Functions.ILike(p.PrimerApellido, patron, "\\")
                || (p.SegundoApellido != null && EF.Functions.ILike(p.SegundoApellido, patron, "\\"))
                || EF.Functions.ILike(p.NumeroIdentificacion, patron, "\\"));
        }

        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(p => p.PrimerApellido).ThenBy(p => p.SegundoApellido).ThenBy(p => p.Nombre).ThenBy(p => p.Id)
            .Skip((f.Pagina - 1) * f.Tamano).Take(f.Tamano).ToListAsync(ct);
        return new PaginaPersonas(items, total, f.Pagina, f.Tamano);
    }

    public Task<Persona?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default) =>
        db.Personas.AsNoTracking().FirstOrDefaultAsync(p => p.InstitucionId == institucionId && p.Id == id, ct);

    public async Task<(ResultadoAlta Resultado, Persona? Persona)> AltaOReingresoAsync(
        long institucionId, long? usuarioId, Persona datos, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existente = await db.Personas.FirstOrDefaultAsync(p => p.InstitucionId == institucionId
            && p.TipoIdentificacion == datos.TipoIdentificacion
            && p.NumeroIdentificacion == datos.NumeroIdentificacion, ct);

        Persona persona;
        ResultadoAlta resultado;
        string? anterior = null;
        if (existente is null)
        {
            persona = datos;
            persona.InstitucionId = institucionId;
            persona.FechaCreacion = DateTimeOffset.UtcNow;
            db.Personas.Add(persona);
            resultado = ResultadoAlta.Creada;
        }
        else if (existente.Estado == EstadoPersona.Pasivo)
        {
            anterior = "{\"estado\":\"Pasivo\"}";
            persona = existente;
            persona.Nombre = datos.Nombre; persona.PrimerApellido = datos.PrimerApellido;
            persona.SegundoApellido = datos.SegundoApellido; persona.FechaNacimiento = datos.FechaNacimiento;
            persona.Correo = datos.Correo; persona.Telefono = datos.Telefono; persona.Direccion = datos.Direccion;
            persona.UnidadId = datos.UnidadId;
            persona.ContactosEmergenciaJson = datos.ContactosEmergenciaJson;
            persona.BeneficiariosJson = datos.BeneficiariosJson;
            persona.CamposAdicionalesJson = datos.CamposAdicionalesJson;
            persona.FechaIngreso = datos.FechaIngreso;
            persona.FechaBaseAntiguedad = datos.FechaBaseAntiguedad;
            persona.Estado = EstadoPersona.Activo;
            resultado = ResultadoAlta.Reabierta;
        }
        else
        {
            return (ResultadoAlta.Duplicada, null);
        }

        try
        {
            await db.SaveChangesAsync(ct); // asigna el Id (altas)
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = institucionId,
                UsuarioId = usuarioId,
                Accion = resultado == ResultadoAlta.Creada ? "persona_alta" : "persona_reingreso",
                Entidad = "persona",
                EntidadId = persona.Id.ToString(CultureInfo.InvariantCulture),
                ValorAnterior = anterior,
                ValorNuevo = "{\"estado\":\"" + persona.Estado + "\"}",
                Fecha = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return (ResultadoAlta.Duplicada, null); // carrera: otra alta concurrente con la misma identificacion
        }
        return (resultado, persona);
    }
}
