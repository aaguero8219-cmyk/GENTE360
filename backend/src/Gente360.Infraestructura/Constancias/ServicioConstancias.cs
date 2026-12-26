using System.Security.Cryptography;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Plazas;
using Microsoft.Extensions.Options;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Resuelve los datos de una constancia, genera el PDF, lo guarda y lo persiste (con su fila de verificacion publica),
/// todo en una emision. Reglas (seccion 5.1.5 del diseno):
/// persona debe estar Activa (si no, <see cref="MotivoFalloEmision.PersonaInactiva"/>); Laboral y Salarial exigen
/// nombramiento vigente hoy (si no, <see cref="MotivoFalloEmision.SinNombramientoVigente"/>); Salarial exige ademas
/// una plaza con monto base (si no, <see cref="MotivoFalloEmision.SinSalario"/>); TiempoLaborado solo requiere la
/// persona Activa y su FechaBaseAntiguedad. El numero oficial lo asigna el repositorio dentro de la transaccion.
/// </summary>
public sealed class ServicioConstancias(
    IPersonaRepositorio personas,
    INombramientoRepositorio nombramientos,
    IPlazaRepositorio plazas,
    IPeriodoNoComputableRepositorio periodos,
    IInstitucionRepositorio instituciones,
    ICatalogoRepositorio catalogos,
    IReloj reloj,
    IGeneradorConstanciaPdf generador,
    IAlmacenObjetos almacen,
    IConstanciaRepositorio repo,
    IOptions<ConstanciasOpciones> opciones) : IServicioConstancias
{
    public async Task<EmisionConstancia> EmitirAsync(
        long institucionId, long personaId, TipoConstancia tipo, long actorId, CancellationToken ct = default)
    {
        if (tipo == TipoConstancia.CarreraProfesional) return new EmisionConstancia(null, MotivoFalloEmision.TipoNoSoportado);
        var (fuente, fallo) = await ResolverFuenteAsync(institucionId, personaId, tipo, ct);
        if (fuente is null) return new EmisionConstancia(null, fallo);

        var persona = fuente.Persona;
        var hoy = fuente.Hoy;
        var institucionNombre = fuente.InstitucionNombre;
        var nombreCompleto = fuente.NombreCompleto;

        var codigo = CodigoAleatorio();
        var url = opciones.Value.UrlVerificacionBase + codigo;

        // El numero oficial lo asigna el repositorio dentro de la transaccion; aun no se conoce al generar el PDF.
        // La autenticidad del documento descansa en el codigo + QR + verificacion en linea (no en el numero impreso).
        var datos = DatosDe(fuente, "", codigo, url);

        var pdf = generador.Generar(datos);
        var huella = CalculadoraHuella.Sha256(new MemoryStream(pdf));
        var referencia = await almacen.GuardarAsync(new MemoryStream(pdf), "constancia-" + codigo + ".pdf", ct);

        var snapshot = JsonSerializer.Serialize(new
        {
            tipo = tipo.ToString(),
            institucion = institucionNombre,
            persona = nombreCompleto,
            tipoIdentificacion = persona.TipoIdentificacion.ToString(),
            numeroIdentificacion = persona.NumeroIdentificacion,
            puesto = fuente.Puesto,
            clase = fuente.Clase,
            jornada = fuente.Jornada,
            condicion = fuente.Condicion,
            unidad = fuente.Unidad,
            fechaIngreso = persona.FechaIngreso,
            salarioBase = fuente.SalarioBase,
            antiguedadAnios = fuente.AntiguedadAnios,
            antiguedadMeses = fuente.AntiguedadMeses,
            codigo,
            fechaEmision = hoy,
        });

        var instante = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var c = new ConstanciaEmitida
        {
            InstitucionId = institucionId,
            PersonaId = personaId,
            Tipo = tipo,
            Codigo = codigo,
            HuellaSha256 = huella,
            ReferenciaObjeto = referencia,
            ContenidoSnapshotJson = snapshot,
            Estado = EstadoConstancia.Vigente,
            EmitidoPor = actorId,
            FechaEmision = instante,
        };
        var v = new VerificacionConstancia
        {
            Codigo = codigo,
            InstitucionId = institucionId,
            InstitucionNombre = institucionNombre,
            PersonaNombre = nombreCompleto,
            Tipo = tipo,
            FechaEmision = hoy,
            HuellaSha256 = huella,
            Vigente = true,
        };

        await repo.CrearAsync(c, v, actorId, ct);
        return new EmisionConstancia(c, null);
    }

    public async Task<ConstanciaParaFirma> GenerarParaFirmaAsync(
        long institucionId, long personaId, TipoConstancia tipo, CancellationToken ct = default)
    {
        if (tipo == TipoConstancia.CarreraProfesional) return new ConstanciaParaFirma(null, MotivoFalloEmision.TipoNoSoportado, "");
        var (fuente, fallo) = await ResolverFuenteAsync(institucionId, personaId, tipo, ct);
        if (fuente is null) return new ConstanciaParaFirma(null, fallo, "");

        // Sin codigo/numero/url: la constancia oficial no tiene verificacion publica de GENTE360 (la firma la da RUBRICA).
        var datos = DatosDe(fuente, "", "", "");
        var pdf = generador.Generar(datos, conQrVerificacion: false);
        return new ConstanciaParaFirma(pdf, null, fuente.NombreCompleto);
    }

    /// <summary>Datos comunes de la persona/nombramiento ya validados; el llamador pone numero/codigo/url.</summary>
    private sealed record Fuente(
        TipoConstancia Tipo, Persona Persona, DateOnly Hoy, string InstitucionNombre, string NombreCompleto,
        string? Puesto, string? Clase, string? Jornada, string? Condicion, string? Unidad,
        decimal? SalarioBase, int? AntiguedadAnios, int? AntiguedadMeses);

    private static DatosConstancia DatosDe(Fuente f, string numero, string codigo, string url) => new(
        f.Tipo, f.InstitucionNombre, f.NombreCompleto,
        f.Persona.TipoIdentificacion.ToString(), f.Persona.NumeroIdentificacion,
        f.Puesto, f.Clase, f.Jornada, f.Condicion, f.Unidad,
        f.Persona.FechaIngreso, f.SalarioBase, f.AntiguedadAnios, f.AntiguedadMeses,
        numero, codigo, f.Hoy, url);

    /// <summary>Aplica las reglas de emision (persona activa, nombramiento, salario, antiguedad) y arma la fuente comun.</summary>
    private async Task<(Fuente? Fuente, MotivoFalloEmision? Fallo)> ResolverFuenteAsync(
        long institucionId, long personaId, TipoConstancia tipo, CancellationToken ct)
    {
        var persona = await personas.ObtenerAsync(institucionId, personaId, ct);
        // Sin persona o inactiva: no se emite. El endpoint ya resuelve la persona antes de llamar.
        if (persona is null || persona.Estado != EstadoPersona.Activo)
            return (null, MotivoFalloEmision.PersonaInactiva);

        var hoy = reloj.HoyCR();

        Nombramiento? nombramiento = null;
        if (tipo is TipoConstancia.Laboral or TipoConstancia.Salarial)
        {
            nombramiento = await nombramientos.VigenteEnAsync(institucionId, personaId, hoy, ct);
            if (nombramiento is null)
                return (null, MotivoFalloEmision.SinNombramientoVigente);
        }

        decimal? salarioBase = null;
        if (tipo == TipoConstancia.Salarial)
        {
            if (nombramiento!.PlazaId is not { } plazaId)
                return (null, MotivoFalloEmision.SinSalario);
            var detalle = await plazas.DetalleAsync(institucionId, plazaId, hoy, ct);
            salarioBase = detalle?.Plaza.MontoBase;
            if (salarioBase is not > 0m)
                return (null, MotivoFalloEmision.SinSalario);
        }

        int? antiguedadAnios = null;
        int? antiguedadMeses = null;
        if (tipo == TipoConstancia.TiempoLaborado)
        {
            var noComputables = await periodos.ListarAsync(institucionId, personaId, ct);
            var antiguedad = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, hoy, noComputables);
            antiguedadAnios = antiguedad.Anios;
            antiguedadMeses = antiguedad.Meses;
        }

        var institucionNombre = (await instituciones.ListarAsync(ct))
            .FirstOrDefault(x => x.Id == institucionId)?.Nombre ?? "";

        string? unidadNombre = null;
        if (nombramiento?.UnidadId is { } unidadId)
            unidadNombre = (await catalogos.ListarAsync(institucionId, ct))
                .FirstOrDefault(u => u.Id == unidadId)?.Nombre;

        var nombreCompleto = string.Join(" ", new[] { persona.Nombre, persona.PrimerApellido, persona.SegundoApellido }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        var fuente = new Fuente(tipo, persona, hoy, institucionNombre, nombreCompleto,
            nombramiento?.Puesto, nombramiento?.Clase, nombramiento?.Jornada, nombramiento?.Condicion.ToString(),
            unidadNombre, salarioBase, antiguedadAnios, antiguedadMeses);
        return (fuente, null);
    }

    private static string CodigoAleatorio() => Base64Url(RandomNumberGenerator.GetBytes(16));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
