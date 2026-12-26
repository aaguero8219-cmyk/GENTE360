using System.Security.Cryptography;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Emite la constancia de puntos de carrera profesional (Inc 27, HU-CAR-28): una FOTO a la fecha de emision de los reconocimientos
/// de la persona (Vigente e Historico; nunca Anulado), separados por <see cref="ParametrosCarrera.FechaCorteLey9635"/>
/// (Rige anterior al corte = pre; igual o posterior = post). Reusa ConstanciaEmitida/VerificacionConstancia y su verificacion publica.
/// Privacidad: el PDF y el snapshot llevan SOLO puntos y fechas, jamas montos ni el valor del punto.
/// </summary>
public sealed class ServicioConstanciaCarrera(
    Gente360DbContext db,
    IPersonaRepositorio personas,
    IInstitucionRepositorio instituciones,
    IReloj reloj,
    IGeneradorConstanciaCarreraPdf generador,
    IAlmacenObjetos almacen,
    IConstanciaRepositorio repo,
    IOptions<ConstanciasOpciones> opciones)
{
    private static readonly DateOnly CorteDefecto = new(2018, 12, 4);

    public async Task<EmisionConstancia> EmitirAsync(long institucionId, long personaId, long actorId, CancellationToken ct = default)
    {
        var persona = await personas.ObtenerAsync(institucionId, personaId, ct);
        if (persona is null || persona.Estado != EstadoPersona.Activo)
            return new EmisionConstancia(null, MotivoFalloEmision.PersonaInactiva);

        var corte = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == institucionId)
            .Select(p => (DateOnly?)p.FechaCorteLey9635).FirstOrDefaultAsync(ct) ?? CorteDefecto;

        var recs = await db.Reconocimientos.AsNoTracking()
            .Where(r => r.InstitucionId == institucionId && r.PersonaId == personaId && r.Estado != EstadoReconocimiento.Anulado)
            .OrderBy(r => r.Rige).ThenBy(r => r.Id).ToListAsync(ct);
        if (recs.Count == 0) return new EmisionConstancia(null, MotivoFalloEmision.SinPuntosCarrera);

        var pre = Bloque(recs.Where(r => r.Rige < corte));
        var post = Bloque(recs.Where(r => r.Rige >= corte));

        var hoy = reloj.HoyCR();
        var institucionNombre = (await instituciones.ListarAsync(ct)).FirstOrDefault(x => x.Id == institucionId)?.Nombre ?? "";
        var nombre = string.Join(" ", new[] { persona.Nombre, persona.PrimerApellido, persona.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var codigo = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var url = opciones.Value.UrlVerificacionBase + codigo;

        var pdf = generador.Generar(new DatosConstanciaCarrera(institucionNombre, nombre, persona.TipoIdentificacion.ToString(),
            persona.NumeroIdentificacion, corte, pre, post, "", codigo, hoy, url));
        var huella = CalculadoraHuella.Sha256(new MemoryStream(pdf));
        var referencia = await almacen.GuardarAsync(new MemoryStream(pdf), "constancia-" + codigo + ".pdf", ct);

        // Snapshot SIN montos: solo puntos y fechas.
        var snapshot = JsonSerializer.Serialize(new
        {
            tipo = TipoConstancia.CarreraProfesional.ToString(),
            institucion = institucionNombre,
            persona = nombre,
            tipoIdentificacion = persona.TipoIdentificacion.ToString(),
            numeroIdentificacion = persona.NumeroIdentificacion,
            fechaCorteLey9635 = corte.ToString("yyyy-MM-dd"),
            preLey9635 = Proyectar(pre),
            postLey9635 = Proyectar(post),
            codigo,
            fechaEmision = hoy.ToString("yyyy-MM-dd"),
        });

        var c = new ConstanciaEmitida
        {
            InstitucionId = institucionId, PersonaId = personaId, Tipo = TipoConstancia.CarreraProfesional, Codigo = codigo,
            HuellaSha256 = huella, ReferenciaObjeto = referencia, ContenidoSnapshotJson = snapshot, Estado = EstadoConstancia.Vigente,
            EmitidoPor = actorId, FechaEmision = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)),
        };
        var v = new VerificacionConstancia
        {
            Codigo = codigo, InstitucionId = institucionId, InstitucionNombre = institucionNombre, PersonaNombre = nombre,
            Tipo = TipoConstancia.CarreraProfesional, FechaEmision = hoy, HuellaSha256 = huella, Vigente = true,
        };
        await repo.CrearAsync(c, v, actorId, ct);
        return new EmisionConstancia(c, null);
    }

    private static BloqueConstanciaCarrera Bloque(IEnumerable<ReconocimientoCarrera> recs)
    {
        var lineas = recs.Select(r => new LineaConstanciaCarrera(r.AtestadoTipo ?? r.Origen.ToString(), r.Puntos, r.Rige,
            r.SinVencimiento ? null : r.UltimoDiaPago, r.SinVencimiento, r.Estado.ToString())).ToList();
        return new BloqueConstanciaCarrera(lineas.Sum(l => l.Puntos), lineas);
    }

    private static object Proyectar(BloqueConstanciaCarrera b) => new
    {
        totalPuntos = b.TotalPuntos,
        lineas = b.Lineas.Select(l => new
        {
            tipo = l.Tipo, puntos = l.Puntos, rige = l.Rige.ToString("yyyy-MM-dd"),
            ultimoDiaPago = l.UltimoDiaPago?.ToString("yyyy-MM-dd"), sinVencimiento = l.SinVencimiento, estado = l.Estado,
        }).ToList(),
    };
}

/// <summary>
/// Fachada de <see cref="IServicioConstancias"/>: las constancias de carrera las emite <see cref="ServicioConstanciaCarrera"/>;
/// el resto (laboral, salarial, tiempo laborado) sigue en <see cref="ServicioConstancias"/>. La constancia de carrera no es "oficial" (RUBRICA).
/// </summary>
public sealed class ServicioConstanciasConCarrera(ServicioConstancias general, ServicioConstanciaCarrera carrera) : IServicioConstancias
{
    public Task<EmisionConstancia> EmitirAsync(long institucionId, long personaId, TipoConstancia tipo, long actorId, CancellationToken ct = default) =>
        tipo == TipoConstancia.CarreraProfesional
            ? carrera.EmitirAsync(institucionId, personaId, actorId, ct)
            : general.EmitirAsync(institucionId, personaId, tipo, actorId, ct);

    public Task<ConstanciaParaFirma> GenerarParaFirmaAsync(long institucionId, long personaId, TipoConstancia tipo, CancellationToken ct = default) =>
        general.GenerarParaFirmaAsync(institucionId, personaId, tipo, ct);
}
