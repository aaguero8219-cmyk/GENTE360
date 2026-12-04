using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Firma;
using Gente360.Infraestructura.Persistencia;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Callback de ENTREGA de RUBRICA: cuando un paquete de firma cierra, RUBRICA hace POST multipart/form-data con el
/// resultado. Es la UNICA entrada sin JWT del sistema (AllowAnonymous), autenticada por HMAC. Diseno Inc 14, 6.4.
///
/// Pasos (en ESTE orden):
///  1. Leer el multipart conservando los BYTES CRUDOS de la parte 'resumen' (el HMAC es sobre esos bytes exactos;
///     re-serializar el JSON cambiaria la firma y rechazaria entregas validas).
///  2. HMAC-SHA256(SecretoAvisos UTF-8, resumenBytes) comparado en TIEMPO CONSTANTE con X-Rubrica-Firma. No cuadra -> 401.
///  3. Deserializar el resumen; X-Rubrica-Evento (cabecera) debe igualar resumen.eventoId. Distinto -> 400.
///  4. Parsear el 'inst' de referenciaExterna (g360-{inst}-...) y FIJAR el contexto de institucion imperativamente:
///     sin institucion fijada la RLS de solicitud_firma no deja leer la fila. Actor = sistema (UsuarioId nulo).
///  5. Buscar la SolicitudFirma por referenciaExterna. No existe -> 404.
///  6. Idempotencia: si la solicitud ya no esta Enviada (evento repetido) -> 200 sin efectos (RUBRICA reintenta 24h).
///  7. Completada -> archivar cada PDF firmado como Documento (huella verificada), MarcarFirmada + cierre del flujo.
///     No-Completada -> MarcarNoCompletada + cierre del flujo. Siempre 2xx salvo 401/400 de autenticacion del evento.
/// </summary>
public static class RubricaCallbackEndpoints
{
    public const string CabeceraFirma = "X-Rubrica-Firma";
    public const string CabeceraEvento = "X-Rubrica-Evento";
    public const string Ruta = "/integracion/rubrica/entrega";

    // Estado de NIVEL PAQUETE segun el emisor real (EstadoPaquete.Completado, masculino). El estado por documento
    // es "Completada" (femenino), pero el resumen.estado que decide el cierre es el del paquete.
    private const string EstadoPaqueteCompletado = "Completado";
    /// <summary>Tope por PARTE del multipart (resumen o cada PDF), para no bufferear sin limite antes del HMAC.</summary>
    private const long LimiteParteBytes = 25L * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapRubricaCallback(this IEndpointRouteBuilder app)
    {
        app.MapPost(Ruta, Recibir).AllowAnonymous();
    }

    private static async Task<IResult> Recibir(
        HttpRequest request,
        IOptions<RubricaOpciones> opciones,
        ContextoInstitucionPeticion contexto,
        ISolicitudFirmaRepositorio solicitudes,
        IAlmacenDocumentoFirmado almacenFirmado,
        IEnumerable<ICierreFirma> cierres,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var log = loggerFactory.CreateLogger("RubricaCallback");
        var opc = opciones.Value;
        if (!opc.Habilitado || string.IsNullOrEmpty(opc.SecretoAvisos))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        if (!EsMultipart(request.ContentType, out var boundary))
            return Results.StatusCode(StatusCodes.Status400BadRequest);

        // Paso 1: bytes crudos del resumen + los PDF firmados, sin re-serializar nada.
        byte[]? resumenBytes = null;
        var partesDocumento = new List<(int Orden, string Nombre, byte[] Bytes)>();
        var reader = new MultipartReader(boundary, request.Body)
        {
            // Endpoint anonimo: se topa cada PARTE para no bufferear sin limite antes de autenticar el HMAC (incluido un
            // 'resumen' malicioso). El total de la peticion ya esta acotado por Kestrel (MaxRequestBodySize por defecto);
            // los documentos firmados de GENTE360 (constancia/resolucion) son de pocos MB. Ver concern MINOR 2 del reporte.
            BodyLengthLimit = LimiteParteBytes,
        };
        for (var seccion = await reader.ReadNextSectionAsync(ct); seccion is not null;
             seccion = await reader.ReadNextSectionAsync(ct))
        {
            if (!ContentDispositionHeaderValue.TryParse(seccion.ContentDisposition, out var cd)) continue;
            var nombre = HeaderUtilities.RemoveQuotes(cd.Name).Value;
            using var ms = new MemoryStream();
            await seccion.Body.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            if (nombre == "resumen")
                resumenBytes = bytes;
            else if (nombre is not null && nombre.StartsWith("documento-", StringComparison.Ordinal)
                     && int.TryParse(nombre["documento-".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var orden))
            {
                var archivo = HeaderUtilities.RemoveQuotes(cd.FileName).Value;
                partesDocumento.Add((orden, string.IsNullOrEmpty(archivo) ? $"documento-{orden}.pdf" : archivo, bytes));
            }
        }

        if (resumenBytes is null)
        {
            log.LogWarning("Callback de RUBRICA sin parte 'resumen'.");
            return Results.Unauthorized();
        }

        // Paso 2: HMAC en tiempo constante sobre los bytes crudos.
        if (!FirmaValida(request.Headers[CabeceraFirma], Encoding.UTF8.GetBytes(opc.SecretoAvisos), resumenBytes))
        {
            log.LogWarning("Callback de RUBRICA con firma HMAC invalida.");
            return Results.Unauthorized();
        }

        // Paso 3: deserializar y comparar el evento de la cabecera con el del resumen (firmado).
        ResumenEntrega? resumen;
        try { resumen = JsonSerializer.Deserialize<ResumenEntrega>(resumenBytes, Json); }
        catch (JsonException) { resumen = null; }
        if (resumen is null)
            return Results.StatusCode(StatusCodes.Status400BadRequest);

        if (!Guid.TryParse(request.Headers[CabeceraEvento], out var eventoCabecera) || eventoCabecera != resumen.EventoId)
        {
            log.LogWarning("Callback de RUBRICA: el evento de la cabecera no coincide con el del resumen.");
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }

        // Paso 4: resolver y FIJAR la institucion ANTES de leer (circularidad con la RLS, 12.2).
        var inst = ParsearInstitucion(resumen.ReferenciaExterna);
        if (inst is null)
        {
            log.LogWarning("Callback de RUBRICA: referenciaExterna sin institucion parseable.");
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }
        contexto.Establecer(inst.Value);

        // Paso 5: buscar la solicitud (ya con la institucion fijada; si no, la RLS la esconde).
        var s = await solicitudes.PorReferenciaAsync(inst.Value, resumen.ReferenciaExterna!, ct);
        if (s is null)
        {
            log.LogWarning("Callback de RUBRICA: no hay SolicitudFirma para la referencia {Ref} (inst {Inst}).",
                resumen.ReferenciaExterna, inst);
            return Results.NotFound();
        }

        // Paso 6: idempotencia. El repo Marcar* no tiene guard de estado: lo ponemos aqui. Si ya no esta Enviada,
        // el evento (u otro) ya cerro la solicitud: 200 sin efectos (RUBRICA reintenta con el mismo evento hasta 24h).
        if (s.Estado != EstadoFirma.Enviada)
        {
            log.LogInformation("Callback de RUBRICA repetido/ya cerrado para {Ref} (estado {Estado}): sin efectos.",
                s.ReferenciaExterna, s.Estado);
            return Results.Ok();
        }

        // Paso 7: segun el estado del paquete.
        return string.Equals(resumen.Estado, EstadoPaqueteCompletado, StringComparison.OrdinalIgnoreCase)
            ? await CerrarCompletada(s, resumen, partesDocumento, inst.Value, solicitudes, almacenFirmado, cierres, eventoCabecera, log, ct)
            : await CerrarNoCompletada(s, inst.Value, solicitudes, cierres, eventoCabecera, log, ct);
    }

    private static async Task<IResult> CerrarCompletada(
        SolicitudFirma s, ResumenEntrega resumen, List<(int Orden, string Nombre, byte[] Bytes)> partes, long inst,
        ISolicitudFirmaRepositorio solicitudes, IAlmacenDocumentoFirmado almacenFirmado, IEnumerable<ICierreFirma> cierres,
        Guid evento, ILogger log, CancellationToken ct)
    {
        if (partes.Count == 0)
        {
            log.LogError("Callback Completada para {Ref} sin partes documento-*.", s.ReferenciaExterna);
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }
        if (s.PersonaId is not { } personaId)
        {
            // Invariante: quien crea la solicitud (T5/T7) debe fijar la persona del expediente. 500 => RUBRICA reintenta.
            log.LogError("Callback Completada para {Ref} pero la SolicitudFirma no tiene PersonaId.", s.ReferenciaExterna);
            return Results.StatusCode(StatusCodes.Status500InternalServerError);
        }

        // Verificar la huella de CADA PDF contra el resumen (firmado por el HMAC) ANTES de archivar nada.
        var docsResumen = resumen.Documentos ?? [];
        foreach (var (orden, _, bytes) in partes)
        {
            var dto = docsResumen.FirstOrDefault(d => d.Orden == orden);
            var huellaReal = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (dto?.Sha256 is null || !string.Equals(dto.Sha256, huellaReal, StringComparison.OrdinalIgnoreCase))
            {
                log.LogError("Callback Completada para {Ref}: la huella del documento-{Orden} no coincide con el resumen.",
                    s.ReferenciaExterna, orden);
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            }
        }

        // Archivar (orden ascendente). El PDF principal (el de menor orden) es el que liga la solicitud.
        long? documentoPrincipal = null;
        foreach (var (orden, nombre, bytes) in partes.OrderBy(p => p.Orden))
        {
            var huella = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var docId = await almacenFirmado.GuardarAsync(inst, s.Tipo, personaId, nombre, bytes, huella, ct);
            documentoPrincipal ??= docId;
        }

        // MarcarFirmada lleva el guard de estado en su transaccion: si otra entrega concurrente/reintento ya la cerro,
        // devuelve false y NO despachamos el cierre (asi el efecto del flujo corre una sola vez). 200 igual (Entregada).
        if (!await solicitudes.MarcarFirmadaAsync(inst, s.Id, documentoPrincipal!.Value, evento, ct))
            return Results.Ok();

        await DespacharAsync(cierres, s.Tipo,
            c => c.CerrarCompletadaAsync(inst, s, documentoPrincipal.Value, ct), s, log, ct);
        return Results.Ok();
    }

    private static async Task<IResult> CerrarNoCompletada(
        SolicitudFirma s, long inst, ISolicitudFirmaRepositorio solicitudes, IEnumerable<ICierreFirma> cierres,
        Guid evento, ILogger log, CancellationToken ct)
    {
        // Guard de estado en la transaccion: una sola vez (ver MarcarFirmada). Si ya se cerro, no re-despachamos.
        if (!await solicitudes.MarcarNoCompletadaAsync(inst, s.Id, evento, ct))
            return Results.Ok();
        await DespacharAsync(cierres, s.Tipo, c => c.CerrarNoCompletadaAsync(inst, s, ct), s, log, ct);
        return Results.Ok();
    }

    /// <summary>Despacha al handler de cierre por Tipo. Sin handler: se loguea y sigue (el PDF ya quedo archivado;
    /// no se puede "des-firmar"). En T4 no hay handlers reales; T6/T9 los registran, y el test inyecta un doble.</summary>
    private static async Task DespacharAsync(IEnumerable<ICierreFirma> cierres, TipoFirma tipo,
        Func<ICierreFirma, Task> accion, SolicitudFirma s, ILogger log, CancellationToken ct)
    {
        var handler = cierres.FirstOrDefault(c => c.Tipo == tipo);
        if (handler is null)
        {
            log.LogError("Callback de RUBRICA: sin ICierreFirma para el tipo {Tipo} (solicitud {Ref}).",
                tipo, s.ReferenciaExterna);
            return;
        }
        await accion(handler);
    }

    private static bool EsMultipart(string? contentType, out string boundary)
    {
        boundary = "";
        if (string.IsNullOrEmpty(contentType) || !MediaTypeHeaderValue.TryParse(contentType, out var mt)
            || !mt.MediaType.Value!.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
            return false;
        var b = HeaderUtilities.RemoveQuotes(mt.Boundary).Value;
        if (string.IsNullOrEmpty(b)) return false;
        boundary = b;
        return true;
    }

    private static bool FirmaValida(string? cabecera, byte[] secreto, byte[] resumen)
    {
        if (string.IsNullOrEmpty(cabecera)) return false;
        const string prefijo = "sha256=";
        var hex = cabecera.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase) ? cabecera[prefijo.Length..] : cabecera;
        var esperado = Convert.ToHexStringLower(HMACSHA256.HashData(secreto, resumen));
        // FixedTimeEquals devuelve false si difieren los largos; nunca abre un canal de tiempo.
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(esperado), Encoding.ASCII.GetBytes(hex));
    }

    /// <summary>La institucion va codificada en referenciaExterna: g360-{inst}-const-{id}-{intento} / ...-accion-...</summary>
    private static long? ParsearInstitucion(string? referencia)
    {
        if (string.IsNullOrEmpty(referencia)) return null;
        var partes = referencia.Split('-');
        if (partes.Length < 2 || !partes[0].Equals("g360", StringComparison.OrdinalIgnoreCase)) return null;
        return long.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
    }

    // Espejo EXACTO del emisor (RUBRICA EntregasWorker.ResumenDeEntrega + DocumentosDeSistema.DocumentoDeSistemaDto),
    // serializado con JsonSerializerDefaults.Web: el hash del documento viaja como 'sha256', NO 'huella'.
    private sealed record ResumenEntrega(Guid EventoId, string? Codigo, string? ReferenciaExterna, string? Estado,
        DateTime Fecha, List<DocumentoResumen>? Documentos);

    private sealed record DocumentoResumen(int Orden, string? Titulo, string? NombreArchivo, string? Estado,
        string? MotivoRechazo, string? Sha256);
}
