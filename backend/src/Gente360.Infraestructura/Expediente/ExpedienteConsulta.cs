using Gente360.Dominio.Comun;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

/// <summary>Compone la vista 360 y la linea de tiempo desde los repositorios existentes. Solo lectura, sin tablas propias.</summary>
public sealed class ExpedienteConsulta(
    IPersonaRepositorio personas, INombramientoRepositorio nombramientos, IAtestadoRepositorio atestados,
    IPeriodoNoComputableRepositorio periodos, IDocumentoRepositorio documentos, Gente360DbContext db, IReloj reloj)
    : IExpedienteConsulta
{
    public async Task<ExpedienteResumen?> ObtenerResumenAsync(long institucionId, long personaId, CancellationToken ct = default)
    {
        if (await personas.ObtenerAsync(institucionId, personaId, ct) is not { } p) return null;
        var hoy = reloj.HoyCR();
        var vigente = await nombramientos.VigenteEnAsync(institucionId, personaId, hoy, ct);
        var antig = CalculadoraAntiguedad.Calcular(p.FechaBaseAntiguedad, hoy, await periodos.ListarAsync(institucionId, personaId, ct));
        var a = await atestados.ListarAsync(institucionId, personaId, ct);
        var docs = await documentos.ListarAsync(institucionId, personaId, ct: ct);

        var estados = a.Grados.Select(x => x.EstadoVerificacion)
            .Concat(a.Certificaciones.Select(x => x.EstadoVerificacion))
            .Concat(a.Capacitaciones.Select(x => x.EstadoVerificacion))
            .Concat(a.Experiencias.Select(x => x.EstadoVerificacion))
            .Concat(a.Idiomas.Select(x => x.EstadoVerificacion))
            .ToList();
        var conteo = new ConteoAtestados(a.Grados.Count, a.Certificaciones.Count, a.Capacitaciones.Count,
            a.Experiencias.Count, a.Idiomas.Count, estados.Count,
            estados.GroupBy(e => e).ToDictionary(g => g.Key, g => g.Count()));

        return new ExpedienteResumen(
            new ResumenPersona(p.Id, p.TipoIdentificacion, p.NumeroIdentificacion, p.Nombre, p.PrimerApellido,
                p.SegundoApellido, p.Correo, p.Telefono, p.UnidadId, p.Estado, p.FechaIngreso, p.FechaBaseAntiguedad,
                p.EstadoCivil, p.Nacionalidad, p.Sexo,
                (await TiposDocumentalesPersona.ConFotoAsync(db, institucionId, [p.Id], ct)).Count > 0 ? TiposDocumentalesPersona.Ruta(p.Id) : null),
            hoy,
            vigente is null ? null : new ResumenNombramiento(vigente.Id, vigente.Puesto, vigente.Clase, vigente.Especialidad,
                vigente.UnidadId, vigente.Jornada, vigente.Condicion, vigente.VigenciaDesde, vigente.VigenciaHasta),
            antig, conteo, docs.Count);
    }

    public async Task<IReadOnlyList<EventoLineaTiempo>?> ObtenerLineaTiempoAsync(long institucionId, long personaId, CancellationToken ct = default)
    {
        if (await personas.ObtenerAsync(institucionId, personaId, ct) is not { } p) return null;
        var eventos = new List<(EventoLineaTiempo E, long Id)>
        {
            (new(p.FechaIngreso, TipoEventoLineaTiempo.Ingreso, "Ingreso a la instituci\u00f3n"), 0),
        };

        foreach (var n in await nombramientos.ListarAsync(institucionId, personaId, ct))
            eventos.Add((new(n.VigenciaDesde, TipoEventoLineaTiempo.Nombramiento, $"Nombramiento: {n.Puesto} ({n.Condicion})"), n.Id));

        var a = await atestados.ListarAsync(institucionId, personaId, ct);
        foreach (var g in a.Grados)
            eventos.Add((new(g.FechaObtencion, TipoEventoLineaTiempo.Grado, $"Grado acad\u00e9mico: {g.Titulo}"), g.Id));
        foreach (var c in a.Certificaciones.Where(c => c.FechaEmision is not null))
            eventos.Add((new(c.FechaEmision!.Value, TipoEventoLineaTiempo.Certificacion, $"Certificaci\u00f3n: {c.Nombre}"), c.Id));

        var ceses = await db.Ceses.AsNoTracking()
            .Where(x => x.InstitucionId == institucionId && x.PersonaId == personaId).ToListAsync(ct);
        foreach (var x in ceses)
            eventos.Add((new(x.Fecha, TipoEventoLineaTiempo.Cese, $"Cese: {x.Motivo}"), x.Id));

        return eventos.OrderBy(t => t.E.Fecha).ThenBy(t => (int)t.E.Tipo).ThenBy(t => t.Id).Select(t => t.E).ToList();
    }
}
