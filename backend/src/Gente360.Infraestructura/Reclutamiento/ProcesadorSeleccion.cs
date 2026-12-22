using System.Globalization;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Infraestructura.Reclutamiento;

/// <summary>
/// Intake de un resultado de RS (R-25-3): upsert de la fila local, y para un adjudicado ubica/crea el expediente de la persona
/// y adjunta sus documentos escaneados. Idempotente por (institucion, concurso).
/// </summary>
public sealed class ProcesadorSeleccion(ISeleccionReclutamientoRepositorio repo, TimeProvider tiempo, Gente360DbContext db,
    IPersonaRepositorio personas, IDocumentoRepositorio documentos, IAlmacenObjetos almacen, IServiceProvider sp)
    : IProcesadorSeleccion
{
    /// <summary>EntidadTipo con que se amarran los documentos descargados de RS (EntidadId = id de la seleccion).</summary>
    public const string EntidadTipoDocumento = "reclutamiento";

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

        if (existente is null)
        {
            try { await repo.AgregarAsync(s, ct); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Entrega concurrente del mismo concurso: la otra ya inserto la fila (indice unico institucion+concurso).
                // Entrega at-least-once: se descarta la entidad fallida y se trata como no-op.
                db.Entry(s).State = EntityState.Detached;
                return;
            }
        }
        else await repo.ActualizarAsync(s, ct);

        // Desierto: sin persona ni descargas.
        if (desierto || dto.Persona is not { } p || string.IsNullOrWhiteSpace(p.Identificacion)) return;

        var personaId = await UbicarOCrearPersonaAsync(institucionId, p, dto.Plaza, ahora, ct);
        if (personaId is null) return;
        if (s.PersonaId != personaId)
        {
            s.PersonaId = personaId;
            await repo.ActualizarAsync(s, ct);
        }
        await AdjuntarDocumentosAsync(institucionId, s.Id, personaId.Value, p.Documentos, ct);
    }

    private async Task<long?> UbicarOCrearPersonaAsync(long inst, SeleccionadoPersonaRs p, SeleccionadoPlazaRs? plaza,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var cedula = PersonaRepositorio.Normalizar(p.Identificacion!);
        var hallada = await db.Personas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.NumeroIdentificacion == cedula, ct);
        if (hallada is not null) return hallada.Id;

        long? unidadId = null;
        if (!string.IsNullOrWhiteSpace(plaza?.Unidad))
            unidadId = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst && u.Codigo == plaza!.Unidad)
                .Select(u => (long?)u.Id).FirstOrDefaultAsync(ct);

        var (nombre, apellido1, apellido2) = SepararNombre(p.Nombre);
        var hoy = DateOnly.FromDateTime(ahora.UtcDateTime);
        var datos = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = nombre, PrimerApellido = apellido1, SegundoApellido = apellido2,
            Correo = p.Correo, Telefono = p.Telefono, Direccion = p.Provincia, UnidadId = unidadId,
            Estado = EstadoPersona.Preingreso, FechaIngreso = hoy, FechaBaseAntiguedad = hoy, FechaCreacion = ahora,
        };
        var (resultado, persona) = await personas.AltaOReingresoAsync(inst, null, datos, null, ct);
        if (persona is not null) return persona.Id;
        if (resultado == ResultadoAlta.UnidadInvalida)
        {
            datos.UnidadId = null;
            return (await personas.AltaOReingresoAsync(inst, null, datos, null, ct)).Persona?.Id;
        }
        // Duplicada por carrera: otra entrega la creo entre la busqueda y el alta.
        return (await db.Personas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.NumeroIdentificacion == cedula, ct))?.Id;
    }

    /// <summary>Mejor esfuerzo: "Ana Maria Mora Solano" -> nombre "Ana Maria", apellidos "Mora" y "Solano".</summary>
    public static (string Nombre, string PrimerApellido, string? SegundoApellido) SepararNombre(string? completo)
    {
        var t = (completo ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return t.Length switch
        {
            0 => ("", "", null),
            1 => (t[0], "", null),
            2 => (t[0], t[1], null),
            _ => (string.Join(' ', t[..^2]), t[^2], t[^1]),
        };
    }

    private async Task AdjuntarDocumentosAsync(long inst, long seleccionId, long personaId,
        IReadOnlyList<DocumentoRs>? docs, CancellationToken ct)
    {
        var aDescargar = (docs ?? []).Where(d => d.TieneArchivo == true && !string.IsNullOrWhiteSpace(d.UrlArchivo)).ToList();
        if (aDescargar.Count == 0) return;
        var cliente = sp.GetService<IClienteReclutamiento>();
        if (cliente is null) return;

        var yaAdjuntos = (await documentos.ListarAsync(inst, personaId, EntidadTipoDocumento, seleccionId, ct))
            .Select(x => x.Nombre).ToHashSet();
        long? tipoDocId = null;
        foreach (var d in aDescargar)
        {
            var nombre = NombreArchivo(d);
            if (yaAdjuntos.Contains(nombre)) continue; // reproceso: no se re-descarga ni se duplica
            byte[] bytes;
            try { (bytes, _) = await cliente.DescargarDocumentoAsync(d.UrlArchivo!, ct); }
            catch (ErrorReclutamientoException ex) when (ex.Estado == 404) { continue; } // el escaneo ya no existe: se omite

            tipoDocId ??= await TiposDocumentalesPersona.AsegurarIngresoAsync(db, inst, ct);
            string referencia;
            await using (var ms = new MemoryStream(bytes, writable: false))
                referencia = await almacen.GuardarAsync(ms, nombre, ct);
            var doc = new Documento
            {
                InstitucionId = inst, PersonaId = personaId, TipoDocumentalId = tipoDocId.Value, Nombre = nombre,
                HuellaSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)),
                ReferenciaObjeto = referencia, TamanoBytes = bytes.LongLength, Confidencialidad = NivelConfidencialidad.Normal,
                EntidadTipo = EntidadTipoDocumento, EntidadId = seleccionId,
            };
            var r = await documentos.AgregarAsync(inst, null, doc, ct);
            if (r != ResultadoDocumento.Creado)
                throw new InvalidOperationException($"No se pudo adjuntar el documento {nombre} de RS: {r}.");
        }
    }

    private static string NombreArchivo(DocumentoRs d)
    {
        var baseNombre = string.IsNullOrWhiteSpace(d.Titulo) ? (d.Tipo ?? "documento") : d.Titulo!;
        var ext = Path.GetExtension(d.UrlArchivo!.Split('?')[0]);
        var limpio = string.Concat(baseNombre.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_')).Trim();
        return $"{limpio}-{d.Id}{(string.IsNullOrEmpty(ext) ? ".pdf" : ext)}";
    }
}
