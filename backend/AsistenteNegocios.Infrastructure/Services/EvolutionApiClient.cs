using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AsistenteNegocios.Infrastructure.Services;

public record EvolutionQrResult(bool Connected, string State, string? QrBase64, string? RawError = null);

public class EvolutionApiClient
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly ILogger<EvolutionApiClient> _logger;

    public EvolutionApiClient(HttpClient http, IConfiguration config, ILogger<EvolutionApiClient> logger)
    {
        _http = http;
        _baseUrl = (config["EvolutionApi:BaseUrl"] ?? "http://evolution_api:8080").TrimEnd('/');
        _apiKey = config["EvolutionApi:ApiKey"] ?? string.Empty;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_baseUrl) && !string.IsNullOrWhiteSpace(_apiKey);

    private HttpRequestMessage CreateRequest(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, $"{_baseUrl}{path}");
        if (!string.IsNullOrWhiteSpace(_apiKey))
            req.Headers.Add("apikey", _apiKey);
        return req;
    }

    public async Task<EvolutionQrResult> CreateOrConnectInstanceAsync(string instanceName, string webhookUrl, CancellationToken ct = default)
    {
        if (!IsConfigured)
            return new(false, "unconfigured", null, "EvolutionApi:BaseUrl o ApiKey no están configurados.");

        try
        {
            // 1. Intentar crear instancia (si ya existe, Evolution responde 403/409 y continuamos a connect)
            using var createReq = CreateRequest(HttpMethod.Post, "/instance/create");
            createReq.Content = JsonContent.Create(new
            {
                instanceName,
                qrcode = true,
                integration = "WHATSAPP-BAILEYS",
                webhook = new
                {
                    url = webhookUrl,
                    byEvents = false,
                    base64 = true,
                    events = new[] { "MESSAGES_UPSERT", "CONNECTION_UPDATE" }
                }
            });
            using var createResp = await _http.SendAsync(createReq, ct);
            var createBody = await createResp.Content.ReadAsStringAsync(ct);

            if (createResp.IsSuccessStatusCode)
            {
                var qr = ExtractBase64Qr(createBody);
                if (!string.IsNullOrWhiteSpace(qr))
                    return new(false, "qrcode", qr);
            }

            // 2. Consultar estado / conectar instancia existente
            var state = await GetConnectionStateAsync(instanceName, ct);
            if (state.Equals("open", StringComparison.OrdinalIgnoreCase))
                return new(true, "open", null);

            using var connReq = CreateRequest(HttpMethod.Get, $"/instance/connect/{Uri.EscapeDataString(instanceName)}");
            using var connResp = await _http.SendAsync(connReq, ct);
            var connBody = await connResp.Content.ReadAsStringAsync(ct);
            var qr2 = ExtractBase64Qr(connBody);
            return new(false, string.IsNullOrWhiteSpace(qr2) ? state : "qrcode", qr2);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error conectando instancia Evolution {Instance}", instanceName);
            return new(false, "error", null, ex.Message);
        }
    }

    public async Task<string> GetConnectionStateAsync(string instanceName, CancellationToken ct = default)
    {
        if (!IsConfigured) return "unconfigured";
        try
        {
            using var req = CreateRequest(HttpMethod.Get, $"/instance/connectionState/{Uri.EscapeDataString(instanceName)}");
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return "disconnected";
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("instance", out var inst) && inst.TryGetProperty("state", out var st))
                return st.GetString() ?? "unknown";
            return "unknown";
        }
        catch
        {
            return "error";
        }
    }

    public async Task<bool> SendTextAsync(string instanceName, string remoteJid, string text, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(instanceName) || string.IsNullOrWhiteSpace(remoteJid))
            return false;
        try
        {
            using var req = CreateRequest(HttpMethod.Post, $"/message/sendText/{Uri.EscapeDataString(instanceName)}");
            req.Content = JsonContent.Create(new { number = remoteJid, text });
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error enviando WhatsApp vía Evolution ({Instance})", instanceName);
            return false;
        }
    }

    public async Task<bool> SendImageAsync(string instanceName, string remoteJid, string mediaUrl, string caption = "", CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(instanceName) || string.IsNullOrWhiteSpace(remoteJid) || string.IsNullOrWhiteSpace(mediaUrl))
            return false;
        try
        {
            using var req = CreateRequest(HttpMethod.Post, $"/message/sendMedia/{Uri.EscapeDataString(instanceName)}");
            req.Content = JsonContent.Create(new
            {
                number = remoteJid,
                mediatype = "image",
                media = mediaUrl,
                caption
            });
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error enviando imagen WhatsApp vía Evolution ({Instance})", instanceName);
            return false;
        }
    }

    /// <summary>Descarga el base64 de un audio o imagen desde Evolution API si el webhook no lo incluyó en línea.</summary>
    public async Task<(string Base64, string MimeType)?> GetMediaBase64Async(string instanceName, string messageId, string defaultMime = "audio/ogg", CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(instanceName) || string.IsNullOrWhiteSpace(messageId))
            return null;
        try
        {
            using var req = CreateRequest(HttpMethod.Post, $"/chat/getBase64FromMediaMessage/{Uri.EscapeDataString(instanceName)}");
            req.Content = JsonContent.Create(new
            {
                message = new { key = new { id = messageId } },
                convertToMp4 = false
            });
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var b64 = doc.RootElement.TryGetProperty("base64", out var b) ? b.GetString() ?? "" : "";
            var mime = doc.RootElement.TryGetProperty("mimetype", out var m) ? (m.GetString() ?? defaultMime).Split(';')[0].Trim() : defaultMime;
            if (string.IsNullOrWhiteSpace(b64)) return null;
            return (b64, string.IsNullOrWhiteSpace(mime) ? defaultMime : mime);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error descargando media base64 desde Evolution ({Instance}, {MsgId})", instanceName, messageId);
            return null;
        }
    }

    private static string? ExtractBase64Qr(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("base64", out var b64))
                return b64.GetString();
            if (doc.RootElement.TryGetProperty("qrcode", out var qrObj) && qrObj.ValueKind == JsonValueKind.Object)
            {
                if (qrObj.TryGetProperty("base64", out var b64Inner))
                    return b64Inner.GetString();
            }
        }
        catch { }
        return null;
    }
}
