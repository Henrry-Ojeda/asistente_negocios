using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AsistenteNegocios.Api.Hubs;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Infrastructure.Persistence;
using AsistenteNegocios.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AsistenteNegocios.Api.Controllers;

[ApiController]
[EnableRateLimiting("webhook")]
[Route("api/webhooks/evolution")]
public class WebhooksController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly GeminiAssistantService _ai;
    private readonly EvolutionApiClient _evolution;
    private readonly IHubContext<InboxHub> _hub;
    private readonly ILogger<WebhooksController> _logger;

    public WebhooksController(
        AppDbContext db,
        GeminiAssistantService ai,
        EvolutionApiClient evolution,
        IHubContext<InboxHub> hub,
        ILogger<WebhooksController> logger)
    {
        _db = db;
        _ai = ai;
        _evolution = evolution;
        _hub = hub;
        _logger = logger;
    }

    [HttpPost("{tenantSlug}")]
    public async Task<IActionResult> ReceiveEvolutionEvent(string tenantSlug, [FromBody] JsonElement payload, CancellationToken ct)
    {
        var evName = payload.TryGetProperty("event", out var evProp) ? evProp.GetString() ?? "" : "";
        if (!evName.Contains("messages.upsert", StringComparison.OrdinalIgnoreCase))
            return Ok(new { ignored = evName });

        var tenant = await _db.Tenants
            .IgnoreQueryFilters()
            .Include(t => t.AiConfig)
            .FirstOrDefaultAsync(t => t.Slug == tenantSlug && t.IsActive, ct);

        if (tenant is null || tenant.AiConfig is null)
            return NotFound(new { message = $"Tenant '{tenantSlug}' no encontrado." });

        // Verificación criptográfica del secreto de webhook por empresa
        if (!string.IsNullOrWhiteSpace(tenant.WebhookSecret))
        {
            var provided = Request.Query["secret"].FirstOrDefault()
                ?? Request.Headers["x-webhook-secret"].FirstOrDefault()
                ?? "";
            var expectedBytes = Encoding.UTF8.GetBytes(tenant.WebhookSecret);
            var providedBytes = Encoding.UTF8.GetBytes(provided);
            if (expectedBytes.Length != providedBytes.Length
                || !CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
            {
                _logger.LogWarning("Webhook rechazado por secreto inválido para tenant {Slug}", tenantSlug);
                return Unauthorized(new { message = "Webhook secret inválido." });
            }
        }

        if (!payload.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Object)
            return Ok(new { ignored = "no_data" });

        var keyEl = dataEl.TryGetProperty("key", out var k) ? k : default;
        var fromMe = keyEl.ValueKind == JsonValueKind.Object && keyEl.TryGetProperty("fromMe", out var fm) && fm.ValueKind == JsonValueKind.True;
        if (fromMe)
            return Ok(new { ignored = "fromMe" });

        var remoteJid = keyEl.ValueKind == JsonValueKind.Object && keyEl.TryGetProperty("remoteJid", out var rj) ? rj.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(remoteJid) || remoteJid.EndsWith("@g.us", StringComparison.OrdinalIgnoreCase) || remoteJid == "status@broadcast")
            return Ok(new { ignored = "group_or_status" });

        var pushName = dataEl.TryGetProperty("pushName", out var pn) ? pn.GetString() ?? "Cliente" : "Cliente";
        var externalId = keyEl.ValueKind == JsonValueKind.Object && keyEl.TryGetProperty("id", out var eid) ? eid.GetString() ?? "" : "";

        // Evitar respuestas duplicadas si Evolution API reintenta el mismo webhook
        if (!string.IsNullOrWhiteSpace(externalId))
        {
            var alreadyProcessed = await _db.Messages
                .IgnoreQueryFilters()
                .AnyAsync(m => m.TenantId == tenant.Id && m.ExternalMessageId == externalId, ct);
            if (alreadyProcessed)
                return Ok(new { ignored = "duplicate_message" });
        }

        // Extraer texto, audio o imagen (base64 en línea o descarga automática desde Evolution API)
        var (text, mediaType, media, mediaMimeFallback) = ExtractMessagePayload(dataEl);
        if (media is null && (mediaType == "audio" || mediaType == "image") && !string.IsNullOrWhiteSpace(externalId))
        {
            var downloaded = await _evolution.GetMediaBase64Async(tenant.EvolutionInstanceName, externalId, mediaMimeFallback, ct);
            if (downloaded.HasValue)
                media = new IncomingMedia(downloaded.Value.MimeType, downloaded.Value.Base64);
        }

        if (string.IsNullOrWhiteSpace(text) && media is null)
            return Ok(new { ignored = "empty_message" });

        var contact = await _db.Contacts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenant.Id && c.WhatsAppJid == remoteJid, ct);

        if (contact is null)
        {
            contact = new Contact
            {
                TenantId = tenant.Id,
                WhatsAppJid = remoteJid,
                Phone = remoteJid.Split('@')[0],
                Name = string.IsNullOrWhiteSpace(pushName) ? "Cliente" : pushName.Trim(),
                Stage = "Nuevo"
            };
            _db.Contacts.Add(contact);
            await _db.SaveChangesAsync(ct);
        }

        var inMsg = new Message
        {
            TenantId = tenant.Id,
            ContactId = contact.Id,
            Sender = MessageSender.Customer,
            Content = string.IsNullOrWhiteSpace(text) ? $"[{mediaType.ToUpperInvariant()} recibido]" : text,
            MediaType = mediaType,
            ExternalMessageId = externalId
        };
        _db.Messages.Add(inMsg);
        contact.LastInteractionUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group($"tenant:{tenant.Id}").SendAsync("NewMessage", new
        {
            inMsg.Id,
            inMsg.ContactId,
            ContactName = contact.Name,
            Sender = inMsg.Sender.ToString(),
            inMsg.Content,
            inMsg.MediaType,
            inMsg.CreatedAtUtc
        }, ct);

        // Si el bot está apagado globalmente o un humano tomó el control del chat, no responde la IA
        if (!tenant.AiConfig.IsBotEnabled || contact.BotPaused)
            return Ok(new { saved = true, botSkipped = true });

        try
        {
            var aiResult = await _ai.GenerateReplyAsync(tenant, tenant.AiConfig, contact, text, media, ct);
            var outMsg = new Message
            {
                TenantId = tenant.Id,
                ContactId = contact.Id,
                Sender = MessageSender.Ai,
                Content = aiResult.ReplyText,
                MediaType = "text"
            };
            _db.Messages.Add(outMsg);
            await _db.SaveChangesAsync(ct);

            await _evolution.SendTextAsync(tenant.EvolutionInstanceName, remoteJid, aiResult.ReplyText, ct);

            // Si el asistente seleccionó fotos reales del catálogo para enviar al cliente, mandarlas por WhatsApp
            if (aiResult.PhotosToSend is { Count: > 0 })
            {
                var publicExternalBase = "https://queseracampoverde.duckdns.org/asistente-api";
                foreach (var (url, caption) in aiResult.PhotosToSend)
                {
                    var fullUrl = url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? url
                        : $"{publicExternalBase}{url}";
                    await _evolution.SendImageAsync(tenant.EvolutionInstanceName, remoteJid, fullUrl, caption, ct);
                }
            }

            await _hub.Clients.Group($"tenant:{tenant.Id}").SendAsync("NewMessage", new
            {
                outMsg.Id,
                outMsg.ContactId,
                ContactName = contact.Name,
                Sender = outMsg.Sender.ToString(),
                outMsg.Content,
                outMsg.MediaType,
                outMsg.CreatedAtUtc,
                aiResult.EscalatedToHuman,
                aiResult.AppointmentCreated
            }, ct);

            return Ok(new { ok = true, replied = true, aiResult.AppointmentCreated, aiResult.EscalatedToHuman });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error procesando mensaje WhatsApp para tenant {Slug}", tenantSlug);
            return Ok(new { ok = false, error = ex.Message });
        }
    }

    private static (string Text, string MediaType, IncomingMedia? Media, string MimeFallback) ExtractMessagePayload(JsonElement dataEl)
    {
        if (!dataEl.TryGetProperty("message", out var msgEl) || msgEl.ValueKind != JsonValueKind.Object)
            return ("", "text", null, "text/plain");

        // Desenvolver mensajes efímeros o viewOnce de WhatsApp
        if (msgEl.TryGetProperty("ephemeralMessage", out var eph) && eph.TryGetProperty("message", out var innerEph))
            msgEl = innerEph;
        else if (msgEl.TryGetProperty("viewOnceMessage", out var vo) && vo.TryGetProperty("message", out var innerVo))
            msgEl = innerVo;
        else if (msgEl.TryGetProperty("viewOnceMessageV2", out var vo2) && vo2.TryGetProperty("message", out var innerVo2))
            msgEl = innerVo2;

        var base64Top = dataEl.TryGetProperty("base64", out var b64Top) && b64Top.ValueKind == JsonValueKind.String
            ? b64Top.GetString() ?? ""
            : "";

        if (msgEl.TryGetProperty("conversation", out var conv) && conv.ValueKind == JsonValueKind.String)
            return (conv.GetString() ?? "", "text", null, "text/plain");

        if (msgEl.TryGetProperty("extendedTextMessage", out var ext) && ext.TryGetProperty("text", out var extTxt))
            return (extTxt.GetString() ?? "", "text", null, "text/plain");

        if (msgEl.TryGetProperty("audioMessage", out var audio))
        {
            var mime = audio.TryGetProperty("mimetype", out var m) ? (m.GetString() ?? "audio/ogg").Split(';')[0].Trim() : "audio/ogg";
            var b64 = !string.IsNullOrWhiteSpace(base64Top)
                ? base64Top
                : (audio.TryGetProperty("base64", out var ab) ? ab.GetString() ?? "" : "");
            return ("", "audio", string.IsNullOrWhiteSpace(b64) ? null : new IncomingMedia(mime, b64), mime);
        }

        if (msgEl.TryGetProperty("imageMessage", out var img))
        {
            var caption = img.TryGetProperty("caption", out var cap) ? cap.GetString() ?? "" : "";
            var mime = img.TryGetProperty("mimetype", out var m) ? (m.GetString() ?? "image/jpeg").Split(';')[0].Trim() : "image/jpeg";
            var b64 = !string.IsNullOrWhiteSpace(base64Top)
                ? base64Top
                : (img.TryGetProperty("base64", out var ib) ? ib.GetString() ?? "" : "");
            return (caption, "image", string.IsNullOrWhiteSpace(b64) ? null : new IncomingMedia(mime, b64), mime);
        }

        return ("", "text", null, "text/plain");
    }
}
