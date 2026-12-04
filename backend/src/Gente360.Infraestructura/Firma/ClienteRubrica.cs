using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Firma;
using Microsoft.Extensions.Options;

namespace Gente360.Infraestructura.Firma;

/// <summary>
/// HttpClient tipado hacia /api/integracion de RUBRICA. La clave va en la cabecera X-Api-Key (ClaveDeApi.Cabecera de
/// RUBRICA). Cualquier respuesta no exitosa lanza <see cref="ErrorRubricaException"/> con el estado y el mensaje.
/// </summary>
public sealed class ClienteRubrica : IClienteRubrica
{
    public const string Cabecera = "X-Api-Key";
    private const string Ruta = "api/integracion/paquetes";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public ClienteRubrica(HttpClient http, IOptions<RubricaOpciones> opciones)
    {
        _http = http;
        var o = opciones.Value;
        if (_http.BaseAddress is null && !string.IsNullOrWhiteSpace(o.BaseUrl))
            _http.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/");
        _http.DefaultRequestHeaders.Remove(Cabecera);
        _http.DefaultRequestHeaders.Add(Cabecera, o.ClaveApi);
    }

    public async Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(new
        {
            titulo = datos.Titulo,
            referenciaExterna = datos.ReferenciaExterna,
            firmantes = datos.Firmantes.Select(c => new { cedula = c }).ToList(),
            urlRetorno = datos.UrlRetorno,
            fechaLimite = datos.FechaLimite?.ToString("yyyy-MM-dd"),
            posicionSugerida = datos.Posicion
        }, Json);

        using var form = new MultipartFormDataContent();
        var archivo = new ByteArrayContent(pdf);
        archivo.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(archivo, "archivos", nombreArchivo);
        form.Add(new StringContent(json, System.Text.Encoding.UTF8), "datos");

        using var resp = await _http.PostAsync(Ruta, form, ct);
        await AsegurarAsync(resp, ct);
        var creado = await resp.Content.ReadFromJsonAsync<PaqueteCreado>(Json, ct);
        return creado ?? throw new ErrorRubricaException((int)resp.StatusCode, "Respuesta vac\u00eda de R\u00daBRICA.");
    }

    public async Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct)
    {
        using var resp = await _http.GetAsync($"{Ruta}/{Uri.EscapeDataString(codigo)}", ct);
        await AsegurarAsync(resp, ct);
        var dto = await resp.Content.ReadFromJsonAsync<PaqueteDto>(Json, ct)
                  ?? throw new ErrorRubricaException((int)resp.StatusCode, "Respuesta vac\u00eda de R\u00daBRICA.");
        return new EstadoPaqueteRubrica(dto.Estado,
            (dto.Documentos ?? []).Select(d => new DocEstado(d.Orden, d.Estado, d.Sha256, d.NombreArchivo, d.MotivoRechazo)).ToList());
    }

    public async Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct)
    {
        using var resp = await _http.GetAsync($"{Ruta}/{Uri.EscapeDataString(codigo)}/documentos/{orden}", ct);
        await AsegurarAsync(resp, ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task CancelarAsync(string codigo, CancellationToken ct)
    {
        using var resp = await _http.PostAsync($"{Ruta}/{Uri.EscapeDataString(codigo)}/cancelar", null, ct);
        await AsegurarAsync(resp, ct);
    }

    private static async Task AsegurarAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        string cuerpo;
        try { cuerpo = await resp.Content.ReadAsStringAsync(ct); } catch { cuerpo = ""; }
        throw new ErrorRubricaException((int)resp.StatusCode, cuerpo);
    }

    private sealed record DocDto(int Orden, string Estado, string? Sha256, string? NombreArchivo, string? MotivoRechazo);
    private sealed record PaqueteDto(string Estado, List<DocDto>? Documentos);
}

/// <summary>Fallo de RUBRICA: el estado HTTP y el cuerpo devuelto.</summary>
public sealed class ErrorRubricaException(int estado, string detalle)
    : Exception($"R\u00daBRICA respondi\u00f3 {estado}: {detalle}")
{
    public int Estado { get; } = estado;
}
