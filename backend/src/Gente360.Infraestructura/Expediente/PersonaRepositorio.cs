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
                        .SetProperty(p => p.EstadoCivil, datos.EstadoCivil)
                        .SetProperty(p => p.Nacionalidad, datos.Nacionalidad)
                        .SetProperty(p => p.Sexo, datos.Sexo)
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

    public async Task ActualizarDatosAsync(long institucionId, long personaId, Gente360.Dominio.Expediente.Actualizaciones.CambiosDatos cambios,
        long actorId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var persona = await db.Personas.FirstOrDefaultAsync(p => p.InstitucionId == institucionId && p.Id == personaId, ct);
        if (persona is null) return;

        // Foto "antes" de los campos sensibles (para la bitacora).
        var antes = Instantanea(persona);

        // Aplicar SOLO los miembros no nulos: null = "no cambia". No se toca ningun campo laboral ni de contacto.
        if (cambios.Nombre is not null) persona.Nombre = cambios.Nombre;
        if (cambios.PrimerApellido is not null) persona.PrimerApellido = cambios.PrimerApellido;
        if (cambios.SegundoApellido is not null) persona.SegundoApellido = cambios.SegundoApellido;
        if (cambios.FechaNacimiento is not null) persona.FechaNacimiento = cambios.FechaNacimiento;
        if (cambios.TipoIdentificacion is not null) persona.TipoIdentificacion = Enum.Parse<TipoIdentificacion>(cambios.TipoIdentificacion, ignoreCase: true);
        // Misma forma canonica que el alta (Normalizar): asi una edicion de identidad no puede esquivar el indice UNIQUE por mayusculas/espacios.
        if (cambios.NumeroIdentificacion is not null) persona.NumeroIdentificacion = Normalizar(cambios.NumeroIdentificacion);
        if (cambios.ContactosEmergencia is not null) persona.ContactosEmergenciaJson = System.Text.Json.JsonSerializer.Serialize(cambios.ContactosEmergencia);
        if (cambios.Beneficiarios is not null) persona.BeneficiariosJson = System.Text.Json.JsonSerializer.Serialize(cambios.Beneficiarios);

        if (cambios.EstadoCivil is not null) persona.EstadoCivil = cambios.EstadoCivil;
        if (cambios.Nacionalidad is not null) persona.Nacionalidad = cambios.Nacionalidad;
        if (cambios.Sexo is not null) persona.Sexo = cambios.Sexo;
        // Dependientes: baja logica + alta de los nuevos con el MISMO contexto/transaccion (atomico con la persona).
        if (cambios.Dependientes is not null)
        {
            var nuevos = cambios.Dependientes.Select(d => new DependienteFamiliar
            {
                Nombre = d.Nombre, TipoIdentificacion = d.TipoIdentificacion, NumeroIdentificacion = d.NumeroIdentificacion,
                Parentesco = d.Parentesco, FechaNacimiento = d.FechaNacimiento, EsCargaFamiliar = d.EsCargaFamiliar,
                TieneDiscapacidad = d.TieneDiscapacidad,
            }).ToList();
            await DependienteFamiliarRepositorio.AplicarReemplazoAsync(db, institucionId, personaId, nuevos, actorId, ct);
        }

        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = actorId,
            Accion = "persona_datos_actualizados",
            Entidad = "persona",
            EntidadId = personaId.ToString(CultureInfo.InvariantCulture),
            ValorAnterior = antes,
            ValorNuevo = Instantanea(persona),
            Fecha = DateTimeOffset.UtcNow,
        });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // El (tipo, numero) resultante choca con otra persona (indice UNIQUE). No se commitea: al salir del using
            // la transaccion revierte, la persona queda intacta. El endpoint lo traduce a 409 sin resolver la solicitud.
            throw new Gente360.Dominio.Expediente.Actualizaciones.IdentificacionDuplicadaException();
        }
    }

    // JSON de los campos sensibles vigentes (identidad + jsonb de contactos/beneficiarios).
    private static string Instantanea(Persona p) => System.Text.Json.JsonSerializer.Serialize(new
    {
        nombre = p.Nombre, primerApellido = p.PrimerApellido, segundoApellido = p.SegundoApellido,
        fechaNacimiento = p.FechaNacimiento, tipoIdentificacion = p.TipoIdentificacion.ToString(),
        numeroIdentificacion = p.NumeroIdentificacion,
        contactosEmergencia = p.ContactosEmergenciaJson, beneficiarios = p.BeneficiariosJson,
        estadoCivil = p.EstadoCivil, nacionalidad = p.Nacionalidad, sexo = p.Sexo,
    });

    public static string Normalizar(string numero) => numero.Trim().ToUpperInvariant();

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
