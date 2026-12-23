using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Aviso (webhook) de Reclutamiento y Seleccion: concurso.adjudicado / concurso.desierto. Entrada sin JWT (AllowAnonymous),
/// autenticada SOLO por HMAC (contrato 4.4). Pasos, en este orden:
///  1. Deshabilitado o sin secreto/institucion configurados -> 503 (convencion de RubricaCallback), sin leer nada.
///  2. Leer los BYTES CRUDOS del cuerpo (con tope) antes de interpretar nada.
///  3. HMAC-SHA256(secreto, fecha + "." + cuerpo) en tiempo constante contra X-Reclutamiento-Firma. No cuadra -> 401.
///  4. Anti-replay: X-Reclutamiento-Fecha (epoch en segundos) a mas de 5 min del reloj -> 401.
///  5. Fijar la institucion IMPERATIVAMENTE (por configuracion: el aviso no la nombra) antes de tocar tablas con RLS.
///  6. Idempotencia por el id del aviso (firmado): ya visto -> 200 sin efectos; el id se marca visto DESPUES de un intake exitoso.
///  7. Intake (IProcesadorSeleccion). Nunca se registra el secreto ni la firma.
/// </summary>
public static class ReclutamientoWebhookEndpoints
{
    public const string Ruta = "/integracion/reclutamiento/webhook";
    public const string CabeceraFirma = "X-Reclutamiento-Firma";
    public const string CabeceraFecha = "X-Reclutamiento-Fecha";
    public const long LimiteCuerpoBytes = 2L * 1024 * 1024;
    public static readonly TimeSpan VentanaReplay = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapReclutamientoWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost(Ruta, Recibir).AllowAnonymous();
    }

    /// <summary>firma = "sha256=" + hex(HMAC_SHA256(secreto, fecha + "." + cuerpoCrudo)); comparacion en tiempo constante.</summary>
    public static bool FirmaValida(string? secreto, string? fecha, byte[] cuerpo, string? cabeceraFirma)
    {
        if (string.IsNullOrEmpty(secreto) || string.IsNullOrEmpty(fecha) || string.IsNullOrEmpty(cabeceraFirma)) return false;
        var prefijo = Encoding.UTF8.GetBytes(fecha + ".");
        var mensaje = new byte[prefijo.Length + cuerpo.Length];
        prefijo.CopyTo(mensaje, 0);
        cuerpo.CopyTo(mensaje, prefijo.Length);
        var esperado = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), mensaje));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(esperado), Encoding.UTF8.GetBytes(cabeceraFirma));
    }

    /// <summary>True si la fecha (epoch en segundos) esta dentro de la ventana respecto al reloj.</summary>
    public static bool FechaVigente(string? fecha, DateTimeOffset ahora) =>
        long.TryParse(fecha, NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s > 0 && s < 253402300799L
        && (ahora - DateTimeOffset.FromUnixTimeSeconds(s)).Duration() <= VentanaReplay;

    private static async Task<IResult> Recibir(
        HttpRequest request,
        IOptions<ReclutamientoOpciones> opciones,
        ContextoInstitucionPeticion contexto,
        IEventoReclutamientoRepositorio eventos,
        IProcesadorSeleccion procesador,
        IServiceProvider sp,
        TimeProvider tiempo,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var log = loggerFactory.CreateLogger("ReclutamientoWebhook");
        var opc = opciones.Value;
        if (!opc.Habilitado || string.IsNullOrEmpty(opc.SecretoWebhook) || opc.InstitucionId <= 0)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        // Bytes crudos con tope: endpoint anonimo, no se bufferea sin limite antes de autenticar.
        if (request.ContentLength is > LimiteCuerpoBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int n;
        while ((n = await request.Body.ReadAsync(buffer, ct)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > LimiteCuerpoBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        var cuerpo = ms.ToArray();

        var fecha = request.Headers[CabeceraFecha].ToString();
        if (!FirmaValida(opc.SecretoWebhook, fecha, cuerpo, request.Headers[CabeceraFirma].ToString()))
        {
            log.LogWarning("Aviso de Reclutamiento con firma HMAC invalida o ausente.");
            return Results.Unauthorized();
        }
        if (!FechaVigente(fecha, tiempo.GetUtcNow()))
        {
            log.LogWarning("Aviso de Reclutamiento fuera de la ventana anti-replay.");
            return Results.Unauthorized();
        }

        string? id, evento, concurso;
        JsonElement datos;
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            var raiz = doc.RootElement;
            id = raiz.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            evento = raiz.TryGetProperty("evento", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            if (!raiz.TryGetProperty("datos", out var d) || d.ValueKind != JsonValueKind.Object)
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            datos = d.Clone();
            concurso = datos.TryGetProperty("concurso", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        }
        catch (JsonException) { return Results.StatusCode(StatusCodes.Status400BadRequest); }

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(concurso) || id.Length > 200 || concurso.Length > 100
            || evento is not ("concurso.adjudicado" or "concurso.desierto"))
            return Results.StatusCode(StatusCodes.Status400BadRequest);

        // La institucion sale de la configuracion (el secreto identifica la instalacion de RS), no del cuerpo.
        var inst = opc.InstitucionId;
        contexto.Establecer(inst);

        if (await eventos.YaRegistradoAsync(inst, id, ct))
        {
            log.LogInformation("Aviso de Reclutamiento repetido {Id}: sin efectos.", id);
            return Results.Ok();
        }

        var jsonDatos = datos.GetRawText();
        SeleccionadoRs? dto = null;
        string json = jsonDatos;
        try
        {
            if (evento == "concurso.adjudicado" && sp.GetService<IClienteReclutamiento>() is { } cliente)
                (dto, json) = await cliente.SeleccionadoAsync(concurso, ct);
        }
        catch (Exception ex) when (ex is ErrorReclutamientoException or HttpRequestException or TimeoutException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // El aviso firmado ya trae el mismo objeto (contrato 4.2): se usa como respaldo si RS no responde.
            log.LogWarning("Aviso {Id}: no se pudo consultar el detalle en RS ({Tipo}); se usa el del aviso.", id, ex.GetType().Name);
            dto = null; json = jsonDatos;
        }
        try
        {
            dto ??= datos.Deserialize<SeleccionadoRs>(Json) ?? new SeleccionadoRs(null, null, null, null, null, null, null, null, null, null, null);
            if (evento == "concurso.desierto") dto = dto with { Resultado = "desierto" };
            await procesador.ProcesarAsync(concurso, inst, dto, json, ct);
            // Se marca como visto SOLO tras un intake exitoso: si fallo, RS reintenta y se reprocesa. El upsert es idempotente
            // y el INSERT es ON CONFLICT DO NOTHING, asi que dos entregas concurrentes son seguras.
            await eventos.RegistrarSiNuevoAsync(inst, id, ct);
        }
        catch (JsonException)
        {
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }
        return Results.Ok();
    }
}
