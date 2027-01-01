using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Expediente;

public sealed class NombramientoRepositorio(Gente360DbContext db, Carrera.IRevisionPorMovimiento? revisionCarrera = null,
    Planillas.AumentoEscala.IAplicacionSalarioReconocido? salarial = null) : INombramientoRepositorio
{
    public Task<Nombramiento?> VigenteEnAsync(long institucionId, long personaId, DateOnly fecha, CancellationToken ct = default) =>
        db.Nombramientos.AsNoTracking().FirstOrDefaultAsync(n => n.InstitucionId == institucionId && n.PersonaId == personaId
            && n.VigenciaDesde <= fecha && (n.VigenciaHasta == null || n.VigenciaHasta > fecha), ct);

    public async Task<IReadOnlyList<Nombramiento>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default) =>
        await db.Nombramientos.AsNoTracking().Where(n => n.InstitucionId == institucionId && n.PersonaId == personaId)
            .OrderBy(n => n.VigenciaDesde).ThenBy(n => n.Id).ToListAsync(ct);

    public async Task<(ResultadoNombramiento Resultado, Nombramiento? Nombramiento)> CrearAsync(
        long institucionId, long? usuarioId, Nombramiento datos, CancellationToken ct = default)
    {
        if (!await db.Personas.AnyAsync(p => p.Id == datos.PersonaId && p.InstitucionId == institucionId, ct))
            return (ResultadoNombramiento.PersonaInexistente, null);
        if (datos.UnidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid && u.InstitucionId == institucionId, ct))
            return (ResultadoNombramiento.UnidadInvalida, null);

        if (datos.JornadaId is { } jid && !await db.Jornadas.AnyAsync(j => j.Id == jid && j.InstitucionId == institucionId && j.Activo, ct))
            return (ResultadoNombramiento.JornadaInvalida, null);

        datos.InstitucionId = institucionId;
        datos.FechaCreacion = DateTimeOffset.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // La plaza es obligatoria en toda alta (el endpoint ya lo exige; se defiende tambien aqui).
            if (datos.PlazaId is not { } plazaId) return (ResultadoNombramiento.PlazaInvalida, null);
            // Calce = Unidad + Clase + Jornada (NO la condicion). La plaza debe existir en la misma institucion y estar Activa.
            var plaza = await db.Plazas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == plazaId && p.InstitucionId == institucionId, ct);
            if (plaza is null || plaza.Estado != EstadoPlaza.Activa
                || plaza.UnidadId != datos.UnidadId || plaza.Clase != datos.Clase || plaza.Jornada != datos.Jornada)
                return (ResultadoNombramiento.PlazaInvalida, null);
            // Sin jornada catalogada explicita, el nombramiento toma la de su plaza.
            datos.JornadaId ??= plaza.JornadaId;

            // Inc 30: con el titular ausente el alta se deriva como sustitucion (nadie la marca a mano). Bloquea la plaza.
            switch (await ReglaSustitucion.EvaluarAsync(db, institucionId, plazaId, datos.PersonaId, datos.VigenciaDesde, datos.VigenciaHasta, datos.Condicion, ct))
            {
                case VeredictoSustitucion.CondicionNoInterina: return (ResultadoNombramiento.SustitutoNoInterino, null);
                case VeredictoSustitucion.ExcedeAusencia: return (ResultadoNombramiento.SustitutoExcedeAusencia, null);
                case VeredictoSustitucion.SustitutoSinRespaldo: return (ResultadoNombramiento.PlazaConSustituto, null);
                case var v: datos.EsSustitucion = v == VeredictoSustitucion.Sustitucion; break;
            }

            db.Nombramientos.Add(datos);
            await db.SaveChangesAsync(ct); // las restricciones de exclusion rechazan el solape (persona) y la doble ocupacion (plaza) aqui
            // Inc 38 (§7.3, revision I-3): un alta contigua en otra categoria es un cambio de categoria aunque no venga de una accion
            // de personal: acota los traslados a Global ya aplicados de la persona, en esta misma transaccion. Orden de bloqueo igual
            // al de la accion de personal: plaza (ReglaSustitucion) -> nombramiento -> candado de la persona -> salario -> insumos.
            if (salarial is not null)
                await salarial.AcotarPorCambioCategoriaAsync(db, institucionId, datos.PersonaId, datos.VigenciaDesde, usuarioId, ct);
            var hasta = datos.VigenciaHasta is { } h ? $"\"{h:yyyy-MM-dd}\"" : "null";
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = institucionId,
                UsuarioId = usuarioId,
                Accion = "nombramiento_alta",
                Entidad = "nombramiento",
                EntidadId = datos.Id.ToString(CultureInfo.InvariantCulture),
                ValorNuevo = $"{{\"personaId\":{datos.PersonaId},\"desde\":\"{datos.VigenciaDesde:yyyy-MM-dd}\",\"hasta\":{hasta},\"esSustitucion\":{(datos.EsSustitucion ? "true" : "false")}}}",
                Fecha = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (ResultadoNombramiento.Creado, datos);
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ExclusionViolation } pgex)
        {
            // Desambiguar por el nombre de la restriccion: doble ocupacion, doble sustituto o solape de la persona.
            return (pgex.ConstraintName switch
            {
                "ex_nombramiento_plaza_ocupacion" => ResultadoNombramiento.PlazaOcupada,
                "ex_nombramiento_plaza_sustitucion" => ResultadoNombramiento.SustitutoTraslapado,
                _ => ResultadoNombramiento.Solapado,
            }, null);
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return (datos.UnidadId is null ? ResultadoNombramiento.PersonaInexistente : ResultadoNombramiento.UnidadInvalida, null);
        }
    }

    public async Task<(ResultadoCese Resultado, Cese? Cese)> CesarAsync(
        long institucionId, long? usuarioId, long personaId, string motivo, DateOnly fecha, string? numeroAccionPersonal,
        CancellationToken ct = default)
    {
        if (!await db.Personas.AnyAsync(p => p.Id == personaId && p.InstitucionId == institucionId, ct))
            return (ResultadoCese.PersonaInexistente, null);
        var vigente = await VigenteEnAsync(institucionId, personaId, fecha, ct);
        if (vigente is null) return (ResultadoCese.SinNombramientoVigente, null);
        if (fecha <= vigente.VigenciaDesde) return (ResultadoCese.FechaInvalida, null); // el rango quedaria vacio

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var original = vigente.VigenciaHasta;
        // Cierre CONDICIONAL: solo prospera si el nombramiento sigue como lo leimos (ante ceses concurrentes gana uno).
        var cerrados = await db.Nombramientos
            .Where(n => n.Id == vigente.Id && n.InstitucionId == institucionId && n.VigenciaHasta == original)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.VigenciaHasta, (DateOnly?)fecha), ct);
        var pasivas = cerrados == 0 ? 0 : await db.Personas
            .Where(p => p.Id == personaId && p.InstitucionId == institucionId && p.Estado == EstadoPersona.Activo)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, EstadoPersona.Pasivo), ct);
        if (pasivas == 0)
        {
            await tx.RollbackAsync(ct); // persona no activa o perdio la carrera: nada cambia
            return (ResultadoCese.SinNombramientoVigente, null);
        }

        var cese = new Cese
        {
            InstitucionId = institucionId,
            PersonaId = personaId,
            NombramientoId = vigente.Id,
            Motivo = motivo,
            Fecha = fecha,
            NumeroAccionPersonal = numeroAccionPersonal,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Ceses.Add(cese);
        await db.SaveChangesAsync(ct);
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = institucionId,
            UsuarioId = usuarioId,
            Accion = "persona_cese",
            Entidad = "persona",
            EntidadId = personaId.ToString(CultureInfo.InvariantCulture),
            ValorAnterior = "{\"estado\":\"Activo\"}",
            ValorNuevo = $"{{\"estado\":\"Pasivo\",\"nombramientoId\":{vigente.Id},\"fecha\":\"{fecha:yyyy-MM-dd}\"}}",
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        // T20: el cese cierra los reconocimientos de carrera. Despues del commit y fail-safe (nunca revierte ni rompe el cese).
        if (revisionCarrera is not null)
            await revisionCarrera.ProcesarSeguroAsync(new Carrera.MovimientoPersonal(institucionId, personaId, Carrera.TipoMovimientoPersonal.Cese, fecha, vigente.Id, null), ct);
        return (ResultadoCese.Cesada, cese);
    }

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;
}
