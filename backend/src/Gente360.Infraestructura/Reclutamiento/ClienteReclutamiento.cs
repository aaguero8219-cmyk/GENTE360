using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Reclutamiento;
using Microsoft.Extensions.Options;

namespace Gente360.Infraestructura.Reclutamiento;

/// <summary>
/// HttpClient tipado hacia la API de integracion de RS. Auth: <c>Authorization: Bearer</c> (+ CF-Access si esta configurado).
/// Toda respuesta no exitosa lanza <see cref="ErrorReclutamientoException"/>.
/// </summary>
public sealed class ClienteReclutamiento : IClienteReclutamiento
{
    private const string PrefijoApi = "/api/integracion/v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public ClienteReclutamiento(HttpClient http, IOptions<ReclutamientoOpciones> opciones)
    {
        _http = http;
        var o = opciones.Value;
        if (_http.BaseAddress is null)
        {
            if (string.IsNullOrWhiteSpace(o.BaseUrl))
                throw new InvalidOperationException("Reclutamiento:BaseUrl no est\u00e1 configurada.");
            _http.BaseAddress = new Uri(o.BaseUrl.Trim().TrimEnd('/') + "/");
        }
        if (string.IsNullOrWhiteSpace(o.Llave))
            throw new InvalidOperationException("Reclutamiento:Llave no est\u00e1 configurada.");

        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", o.Llave);
        _http.DefaultRequestHeaders.Remove("CF-Access-Client-Id");
        _http.DefaultRequestHeaders.Remove("CF-Access-Client-Secret");
        if (!string.IsNullOrWhiteSpace(o.CfAccessClientId) && !string.IsNullOrWhiteSpace(o.CfAccessClientSecret))
        {
            _http.DefaultRequestHeaders.Add("CF-Access-Client-Id", o.CfAccessClientId);
            _http.DefaultRequestHeaders.Add("CF-Access-Client-Secret", o.CfAccessClientSecret);
        }
    }

    public async Task<EstadoRs> EstadoAsync(CancellationToken ct)
    {
        using var resp = await _http.GetAsync("estado", ct);
        await AsegurarAsync(resp, ct);
        return await LeerAsync<EstadoRs>(resp, ct);
    }

    public Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> unidades, bool todoONada, CancellationToken ct)
        => PutAsync("unidades", new { unidades, todoONada }, ct);

    public Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> plazas, bool todoONada, CancellationToken ct)
        => PutAsync("plazas", new { plazas, todoONada }, ct);

    public async Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? desde, CancellationToken ct)
    {
        var ruta = "seleccionados?pendientes=true" + (desde is { } d ? "&desde=" + d.ToString("yyyy-MM-dd") : "");
        using var resp = await _http.GetAsync(ruta, ct);
        await AsegurarAsync(resp, ct);
        var cuerpo = await LeerAsync<ListaSeleccionados>(resp, ct);
        return cuerpo.Seleccionados ?? cuerpo.Resultados ?? [];
    }

    public async Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, CancellationToken ct)
    {
        using var resp = await _http.GetAsync($"seleccionados/{Uri.EscapeDataString(concurso)}", ct);
        await AsegurarAsync(resp, ct);
        var crudo = await resp.Content.ReadAsStringAsync(ct);
        var dto = JsonSerializer.Deserialize<SeleccionadoRs>(crudo, Json)
                  ?? throw new ErrorReclutamientoException((int)resp.StatusCode, "Respuesta vac\u00eda de Reclutamiento.");
        return (dto, crudo);
    }

    public async Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string urlRelativa, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(ResolverUrl(urlRelativa), ct);
        await AsegurarAsync(resp, ct);
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        return (bytes, resp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
    }

    public async Task ConfirmarIngresoAsync(string concurso, IngresoRs ingreso, CancellationToken ct)
    {
        using var resp = await _http.PostAsJsonAsync($"seleccionados/{Uri.EscapeDataString(concurso)}/ingreso", ingreso, Json, ct);
        await AsegurarAsync(resp, ct);
    }

    /// <summary>
    /// La <c>urlArchivo</c> llega como ruta absoluta ("/api/integracion/v1/..."). Se antepone el origen y, si la base
    /// lleva un prefijo antes de "/api/integracion/v1" (p. ej. "/demo"), tambien ese prefijo.
    /// </summary>
    private Uri ResolverUrl(string urlRelativa)
    {
        if (!urlRelativa.StartsWith('/')) return new Uri(_http.BaseAddress!, urlRelativa);
        var ruta = _http.BaseAddress!.AbsolutePath;
        var i = ruta.IndexOf(PrefijoApi, StringComparison.OrdinalIgnoreCase);
        var prefijo = i > 0 ? ruta[..i] : "";
        return new Uri(_http.BaseAddress, prefijo + urlRelativa);
    }

    private async Task<ResultadoPut> PutAsync<T>(string ruta, T cuerpo, CancellationToken ct)
    {
        using var resp = await _http.PutAsJsonAsync(ruta, cuerpo, Json, ct);
        await AsegurarAsync(resp, ct);
        return await LeerAsync<ResultadoPut>(resp, ct);
    }

    private static async Task<T> LeerAsync<T>(HttpResponseMessage resp, CancellationToken ct)
        => await resp.Content.ReadFromJsonAsync<T>(Json, ct)
           ?? throw new ErrorReclutamientoException((int)resp.StatusCode, "Respuesta vac\u00eda de Reclutamiento.");

    private static async Task AsegurarAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        string cuerpo;
        try { cuerpo = await resp.Content.ReadAsStringAsync(ct); } catch { cuerpo = ""; }
        var mensaje = string.IsNullOrWhiteSpace(cuerpo) ? resp.ReasonPhrase ?? "" : cuerpo;
        IReadOnlyList<RechazoRs>? detalle = null;
        try
        {
            var err = JsonSerializer.Deserialize<ErrorDto>(cuerpo, Json);
            if (err?.Error is { Length: > 0 } e) mensaje = e;
            detalle = err?.Detalle;
        }
        catch (JsonException) { /* cuerpo no JSON: se deja el texto crudo */ }
        throw new ErrorReclutamientoException((int)resp.StatusCode, mensaje, detalle);
    }

    private sealed record ErrorDto(string? Error, List<RechazoRs>? Detalle);
    private sealed record ListaSeleccionados(List<SeleccionadoRs>? Seleccionados, List<SeleccionadoRs>? Resultados);
}
