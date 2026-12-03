using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Expediente;

public sealed class PersonaRepositorio(Gente360DbContext db) : IPersonaRepositorio
{
    public const int MaxPalabras = 5;

    public async Task<PaginaPersonas> BuscarAsync(long institucionId, FiltroPersonas f, CancellationToken ct = default)
    {
        var q = db.Personas.AsNoTracking().Where(p => p.InstitucionId == institucionId);
        if (f.Estado is { } estado) q = q.Where(p => p.Estado == estado);
        if (f.UnidadId is { } unidad) q = q.Where(p => p.UnidadId == unidad);
        // Poblacion visible (RF-SEG-02): null = sin restriccion; vacio = nadie. Va DENTRO del filtro por institucion.
        if (f.UnidadesPermitidas is { } permitidas)
        {
            var ids = permitidas.ToArray();
            q = q.Where(p => p.UnidadId != null && ids.Contains(p.UnidadId.Value));
        }

        // Cada palabra debe aparecer en nombre, apellidos o identificacion. Siempre parametrizado (ILIKE con escape).
        foreach (var palabra in (f.Texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxPalabras))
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
        long institucionId, long? usuarioId, Persona datos, DateOnly? fechaBaseAntiguedad, CancellationToken ct = default)
    {
        datos.NumeroIdentificacion = Normalizar(datos.NumeroIdentificacion);
        if (datos.UnidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid && u.InstitucionId == institucionId, ct))
            return (ResultadoAlta.UnidadInvalida, null);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var existente = await db.Personas.AsNoTracking().FirstOrDefaultAsync(p => p.InstitucionId == institucionId
                && p.TipoIdentificacion == datos.TipoIdentificacion
                && p.NumeroIdentificacion == datos.NumeroIdentificacion, ct);

            Persona persona;
            ResultadoAlta resultado;
            string? anterior = null;
            if (existente is null)
            {
                persona = datos;
                persona.InstitucionId = institucionId;
                persona.FechaBaseAntiguedad = fechaBaseAntiguedad ?? datos.FechaIngreso;
                persona.FechaCreacion = DateTimeOffset.UtcNow;
                db.Personas.Add(persona);
                await db.SaveChangesAsync(ct); // asigna el Id
                resultado = ResultadoAlta.Creada;
            }
            else if (existente.Estado == EstadoPersona.Pasivo)
            {
                // Reapertura CONDICIONAL: solo una peticion concurrente ve la fila aun Pasiva (el UPDATE espera
                // el bloqueo de fila y reevalua el WHERE); las demas afectan 0 filas.
                var baseAnt = fechaBaseAntiguedad ?? existente.FechaBaseAntiguedad;
                var filas = await db.Personas
                    .Where(p => p.Id == existente.Id && p.InstitucionId == institucionId && p.Estado == EstadoPersona.Pasivo)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Nombre, datos.Nombre)
                        .SetProperty(p => p.PrimerApellido, datos.PrimerApellido)
                        .SetProperty(p => p.SegundoApellido, datos.SegundoApellido)
                        .SetProperty(p => p.FechaNacimiento, datos.FechaNacimiento)
                        .SetProperty(p => p.Correo, datos.Correo)
                        .SetProperty(p => p.Telefono, datos.Telefono)
                        .SetProperty(p => p.Direccion, datos.Direccion)
                        .SetProperty(p => p.UnidadId, datos.UnidadId)
                        .SetProperty(p => p.ContactosEmergenciaJson, datos.ContactosEmergenciaJson)
                        .SetProperty(p => p.BeneficiariosJson, datos.BeneficiariosJson)
                        .SetProperty(p => p.CamposAdicionalesJson, datos.CamposAdicionalesJson)
                        .SetProperty(p => p.FechaIngreso, datos.FechaIngreso)
                        .SetProperty(p => p.FechaBaseAntiguedad, baseAnt)
                        .SetProperty(p => p.Estado, EstadoPersona.Activo), ct);
                if (filas == 0) return (ResultadoAlta.Duplicada, null); // perdio la carrera
                anterior = "{\"estado\":\"Pasivo\"}";
                resultado = ResultadoAlta.Reabierta;
                persona = existente;
            }
            else
            {
                return (ResultadoAlta.Duplicada, null);
            }

            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = institucionId,
                UsuarioId = usuarioId,
                Accion = resultado == ResultadoAlta.Creada ? "persona_alta" : "persona_reingreso",
                Entidad = "persona",
                EntidadId = persona.Id.ToString(CultureInfo.InvariantCulture),
                ValorAnterior = anterior,
                ValorNuevo = "{\"estado\":\"Activo\"}",
                Fecha = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (resultado == ResultadoAlta.Reabierta)
                persona = (await ObtenerAsync(institucionId, persona.Id, ct))!;
            return (resultado, persona);
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return (ResultadoAlta.Duplicada, null); // carrera: otra alta concurrente con la misma identificacion
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return (ResultadoAlta.UnidadInvalida, null); // la unidad dejo de existir entre el chequeo y el guardado
        }
    }

    public async Task ActualizarContactoAsync(long institucionId, long personaId, string? correo, string? telefono, string? direccion,
        long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Solo estas tres columnas: identidad y datos laborales quedan fuera por construccion.
        var filas = await db.Personas
            .Where(p => p.InstitucionId == institucionId && p.Id == personaId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Correo, correo)
                .SetProperty(p => p.Telefono, telefono)
                .SetProperty(p => p.Direccion, direccion), ct);
        if (filas == 0) return;
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = usuarioId,
            Accion = "persona_contacto_actualizado",
            Entidad = "persona",
            EntidadId = personaId.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = System.Text.Json.JsonSerializer.Serialize(new { correo, telefono, direccion }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // STUB (Task 6): la implementacion real es Task 8.
    public Task ActualizarDatosAsync(long institucionId, long personaId, Gente360.Dominio.Expediente.Actualizaciones.CambiosDatos cambios,
        long actorId, CancellationToken ct = default) => throw new NotImplementedException();

    public static string Normalizar(string numero) => numero.Trim().ToUpperInvariant();

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
