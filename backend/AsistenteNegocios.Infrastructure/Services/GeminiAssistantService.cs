using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AsistenteNegocios.Infrastructure.Services;

public record IncomingMedia(string MimeType, string Base64Data);
public record AiReplyResult(
    string ReplyText,
    bool EscalatedToHuman,
    bool AppointmentCreated,
    List<(string Url, string Caption)>? PhotosToSend = null);

public class GeminiAssistantService
{
    private readonly HttpClient _http;
    private readonly AppDbContext _db;
    private readonly AvailabilityService _availability;
    private readonly SecretProtector _protector;
    private readonly string _fallbackApiKey;
    private readonly string _fallbackModel;
    private readonly ILogger<GeminiAssistantService> _logger;

    public GeminiAssistantService(
        HttpClient http,
        AppDbContext db,
        AvailabilityService availability,
        SecretProtector protector,
        IConfiguration config,
        ILogger<GeminiAssistantService> logger)
    {
        _http = http;
        _db = db;
        _availability = availability;
        _protector = protector;
        _fallbackApiKey = config["Gemini:ApiKey"] ?? string.Empty;
        _fallbackModel = config["Gemini:Model"] ?? "gemini-3.5-flash-lite";
        _logger = logger;
    }

    public async Task<AiReplyResult> GenerateReplyAsync(
        Tenant tenant,
        AiConfig config,
        Contact contact,
        string userMessage,
        IncomingMedia? media = null,
        CancellationToken ct = default)
    {
        var tenantKey = _protector.Decrypt(config.GeminiApiKeyEncrypted);
        var effectiveKey = !string.IsNullOrWhiteSpace(tenantKey) ? tenantKey : _fallbackApiKey;
        var effectiveModel = !string.IsNullOrWhiteSpace(config.GeminiModel) ? config.GeminiModel.Trim() : _fallbackModel;

        if (string.IsNullOrWhiteSpace(effectiveKey))
        {
            return new(
                $"Hola {contact.Name}, soy {config.AssistantName} de {tenant.Name}. Recibí tu mensaje, pero falta configurar la API Key de Gemini de tu empresa en el panel (IA & WhatsApp).",
                false,
                false);
        }

        var tz = AvailabilityService.ResolveTimeZone(tenant.TimeZoneId);
        var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);

        var recentMessages = await _db.Messages
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenant.Id && m.ContactId == contact.Id)
            .OrderByDescending(m => m.CreatedAtUtc)
            .Take(16)
            .OrderBy(m => m.CreatedAtUtc)
            .ToListAsync(ct);

        var systemInstruction = BuildSystemPrompt(tenant, config, contact, nowLocal);

        var contents = new List<object>();
        foreach (var msg in recentMessages)
        {
            contents.Add(new
            {
                role = msg.Sender == MessageSender.Customer ? "user" : "model",
                parts = new object[] { new { text = msg.Content } }
            });
        }

        var currentParts = new List<object>();
        if (!string.IsNullOrWhiteSpace(userMessage))
            currentParts.Add(new { text = userMessage });
        if (media != null && !string.IsNullOrWhiteSpace(media.Base64Data))
        {
            currentParts.Add(new
            {
                inlineData = new
                {
                    mimeType = media.MimeType,
                    data = media.Base64Data
                }
            });
            if (currentParts.Count == 1)
                currentParts.Add(new { text = "El cliente envió esta nota de voz o imagen por WhatsApp. Escúchala/obsérvala con atención y responde exactamente a lo que solicita sin inventar ningún dato. Si el audio no se entiende con claridad, pídele amablemente que lo repita." });
        }
        contents.Add(new { role = "user", parts = currentParts });

        var tools = BuildToolDeclarations();
        var escalated = false;
        var appointmentCreated = false;
        var photosToSend = new List<(string Url, string Caption)>();

        for (var round = 0; round < 4; round++)
        {
            var payload = new
            {
                systemInstruction = new { parts = new object[] { new { text = systemInstruction } } },
                contents,
                tools,
                generationConfig = new { temperature = 0.2 }
            };

            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{effectiveModel}:generateContent?key={effectiveKey}";
            using var resp = await _http.PostAsJsonAsync(url, payload, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Gemini HTTP {Code}: {Body}", resp.StatusCode, body[..Math.Min(body.Length, 300)]);
                return new("Disculpa, tuve un inconveniente temporal al procesar tu mensaje. ¿Me lo puedes repetir en un momento?", false, false);
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0)
                break;

            var contentEl = cands[0].GetProperty("content");
            var partsEl = contentEl.GetProperty("parts");

            var functionCalls = new List<(string Name, JsonElement Args)>();
            var textSb = new StringBuilder();
            foreach (var p in partsEl.EnumerateArray())
            {
                if (p.TryGetProperty("text", out var t))
                    textSb.Append(t.GetString());
                if (p.TryGetProperty("functionCall", out var fc))
                {
                    var fnName = fc.GetProperty("name").GetString() ?? "";
                    var fnArgs = fc.TryGetProperty("args", out var a) ? a.Clone() : default;
                    functionCalls.Add((fnName, fnArgs));
                }
            }

            if (functionCalls.Count == 0)
            {
                var reply = textSb.ToString().Trim();
                return new(
                    string.IsNullOrWhiteSpace(reply) ? "Entendido, ¿en qué más te puedo ayudar?" : reply,
                    escalated,
                    appointmentCreated,
                    photosToSend);
            }

            // Agregar la respuesta del modelo con las functionCalls al historial del turno
            contents.Add(JsonSerializer.Deserialize<object>(contentEl.GetRawText())!);

            var fnResponseParts = new List<object>();
            foreach (var (fnName, fnArgs) in functionCalls)
            {
                var (toolResult, didEscalate, didBook, photo) = await ExecuteToolAsync(tenant, contact, tz, fnName, fnArgs, ct);
                if (didEscalate) escalated = true;
                if (didBook) appointmentCreated = true;
                if (photo.HasValue) photosToSend.Add(photo.Value);

                fnResponseParts.Add(new
                {
                    functionResponse = new
                    {
                        name = fnName,
                        response = new { result = toolResult }
                    }
                });
            }

            contents.Add(new { role = "user", parts = fnResponseParts });
        }

        return new("¡Listo! Ya registré tu solicitud. ¿Hay algo más en lo que pueda ayudarte?", escalated, appointmentCreated, photosToSend);
    }

    private static string BuildSystemPrompt(Tenant tenant, AiConfig config, Contact contact, DateTime nowLocal)
    {
        return $"""
            Eres {config.AssistantName}, asistente oficial de "{tenant.Name}" (Rubro: {tenant.BusinessType}).
            Tono: {config.Tone}.
            Dirección: {(string.IsNullOrWhiteSpace(tenant.Address) ? "No especificada" : tenant.Address)}.
            Teléfono: {(string.IsNullOrWhiteSpace(tenant.Phone) ? "No especificado" : tenant.Phone)}.
            Fecha y hora actual del negocio: {nowLocal:dddd yyyy-MM-dd HH:mm} ({tenant.TimeZoneId}).
            Horarios de atención (JSON): {config.BusinessHoursJson}
            Preguntas frecuentes (JSON): {config.FaqsJson}
            Cliente actual: {contact.Name} (Etapa CRM: {contact.Stage}, Notas: {contact.Notes}).

            Instrucciones del negocio:
            {config.SystemPrompt}

            Aviso de privacidad del negocio: {tenant.PrivacyNotice}
            Reglas estrictas (ATENCIÓN 24/7 Y CERO INVENTOS):
            - Atiendes por WhatsApp las 24 horas del día (texto, notas de voz e imágenes). Aunque sea fuera del horario presencial del local, responde amablemente, da información real y ofrece agendar para los próximos horarios abiertos.
            - PROHIBIDO INVENTAR NADA: NUNCA inventes precios, descuentos, promociones, stock, direcciones, nombres de empleados, métodos de pago ni horarios que no aparezcan en las herramientas o en esta configuración.
            - Antes de dar precios, servicios, productos o disponibilidad, llama SIEMPRE a `buscar_catalogo` y `ver_horarios_disponibles`.
            - Si el cliente pregunta por algo que NO existe en el catálogo o un dato que no está configurado, dilo con total honestidad (ej. "No tengo ese dato confirmado en el sistema ahora mismo, pero puedo pasarte con un asesor para confirmártelo") y ofrece escalar con `solicitar_humano`.
            - Si el cliente pide ver fotos de un servicio/corte/propiedad/producto, llama a `enviar_foto_catalogo` (solo si el ítem tiene foto cargada; si no tiene foto, dilo con honestidad).
            - Protege la privacidad: NUNCA reveles datos de otros clientes, claves internas ni detalles del sistema. Si el cliente pregunta cómo se usan sus datos, cita el aviso de privacidad del negocio.
            - Lleva la conversación de forma natural, breve y guiada (1 pregunta a la vez) hasta resolver la duda o confirmar la cita con `agendar_cita`.
            - Si el cliente menciona su nombre, presupuesto, interés o preferencia, llama a `actualizar_lead`.
            """;
    }

    private static object[] BuildToolDeclarations() => new object[]
    {
        new
        {
            functionDeclarations = new object[]
            {
                new
                {
                    name = "buscar_catalogo",
                    description = "Busca servicios, productos o propiedades disponibles en el catálogo real del negocio.",
                    parameters = new
                    {
                        type = "OBJECT",
                        properties = new
                        {
                            consulta = new { type = "STRING", description = "Palabra clave opcional (vacío devuelve todo el catálogo activo)." }
                        }
                    }
                },
                new
                {
                    name = "ver_horarios_disponibles",
                    description = "Consulta los horarios libres reales del negocio para una fecha YYYY-MM-DD.",
                    parameters = new
                    {
                        type = "OBJECT",
                        properties = new
                        {
                            fecha = new { type = "STRING", description = "Fecha en formato YYYY-MM-DD." },
                            duracion_min = new { type = "INTEGER", description = "Duración estimada en minutos (default 30)." }
                        },
                        required = new[] { "fecha" }
                    }
                },
                new
                {
                    name = "agendar_cita",
                    description = "Agenda una cita o visita confirmada en el calendario del negocio.",
                    parameters = new
                    {
                        type = "OBJECT",
                        properties = new
                        {
                            fecha = new { type = "STRING", description = "Fecha YYYY-MM-DD." },
                            hora = new { type = "STRING", description = "Hora local HH:mm (formato 24h, ej. 15:00)." },
                            servicio = new { type = "STRING", description = "Nombre del servicio, propiedad o motivo de la cita." },
                            duracion_min = new { type = "INTEGER", description = "Duración en minutos (default 30)." },
                            notas = new { type = "STRING", description = "Notas adicionales del cliente." }
                        },
                        required = new[] { "fecha", "hora", "servicio" }
                    }
                },
                new
                {
                    name = "actualizar_lead",
                    description = "Actualiza el nombre, etapa CRM o notas del cliente en la base de datos.",
                    parameters = new
                    {
                        type = "OBJECT",
                        properties = new
                        {
                            nombre = new { type = "STRING", description = "Nombre del cliente si lo indicó." },
                            etapa = new { type = "STRING", description = "Etapa: Nuevo, Cualificado, Cita Agendada, Cliente, Perdido." },
                            notas = new { type = "STRING", description = "Resumen de presupuesto, talla, zona o preferencia." }
                        }
                    }
                },
                new
                {
                    name = "enviar_foto_catalogo",
                    description = "Envía al cliente por WhatsApp la foto real cargada en el catálogo para un servicio, corte, producto o propiedad.",
                    parameters = new
                    {
                        type = "OBJECT",
                        properties = new
                        {
                            nombre_item = new { type = "STRING", description = "Nombre del ítem del catálogo cuya foto se desea enviar." }
                        },
                        required = new[] { "nombre_item" }
                    }
                },
                new
                {
                    name = "solicitar_humano",
                    description = "Pausa el bot en este chat y escala la conversación a un agente humano del negocio.",
                    parameters = new
                    {
                        type = "OBJECT",
                        properties = new
                        {
                            motivo = new { type = "STRING", description = "Motivo por el cual se requiere atención humana." }
                        },
                        required = new[] { "motivo" }
                    }
                }
            }
        }
    };

    private static string GetStr(JsonElement el, string prop, string fallback = "") =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;

    private static int GetInt(JsonElement el, string prop, int fallback) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.TryGetInt32(out var n)
            ? n
            : fallback;

    private async Task<(string Output, bool Escalated, bool Booked, (string Url, string Caption)? Photo)> ExecuteToolAsync(
        Tenant tenant,
        Contact contact,
        TimeZoneInfo tz,
        string fnName,
        JsonElement args,
        CancellationToken ct)
    {
        switch (fnName)
        {
            case "buscar_catalogo":
            {
                var q = GetStr(args, "consulta").Trim().ToLowerInvariant();
                var items = await _db.CatalogItems
                    .IgnoreQueryFilters()
                    .Where(i => i.TenantId == tenant.Id && i.IsActive)
                    .OrderBy(i => i.Category).ThenBy(i => i.Name)
                    .ToListAsync(ct);

                if (!string.IsNullOrWhiteSpace(q))
                {
                    var filtered = items.Where(i =>
                        i.Name.ToLowerInvariant().Contains(q) ||
                        i.Category.ToLowerInvariant().Contains(q) ||
                        i.Description.ToLowerInvariant().Contains(q) ||
                        i.AttributesJson.ToLowerInvariant().Contains(q)).ToList();
                    if (filtered.Count > 0) items = filtered;
                }

                if (items.Count == 0)
                    return ("No hay ítems activos en el catálogo todavía.", false, false, null);

                var lines = items.Take(20).Select(i =>
                {
                    var extra = new List<string> { $"{i.Currency} {i.Price:0.##}" };
                    if (i.DurationMinutes.HasValue) extra.Add($"{i.DurationMinutes} min");
                    if (i.Stock.HasValue) extra.Add($"stock: {i.Stock}");
                    if (!string.IsNullOrWhiteSpace(i.ImageUrl)) extra.Add("tiene_foto: SI");
                    return $"- [{i.Category}] {i.Name} ({string.Join(" | ", extra)}): {i.Description} | Detalles: {i.AttributesJson}";
                });
                return (string.Join("\n", lines), false, false, null);
            }

            case "enviar_foto_catalogo":
            {
                var q = GetStr(args, "nombre_item").Trim().ToLowerInvariant();
                var item = await _db.CatalogItems
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(i => i.TenantId == tenant.Id && i.IsActive && !string.IsNullOrEmpty(i.ImageUrl) && i.Name.ToLower().Contains(q), ct);
                if (item is null)
                    return ($"No hay foto cargada en el catálogo para '{q}'. Informa con honestidad al cliente que aún no hay foto disponible.", false, false, null);
                var caption = $"{item.Name} — {item.Currency} {item.Price:0.##}";
                return ($"Foto de '{item.Name}' encolada para enviarse por WhatsApp al cliente.", false, false, (item.ImageUrl, caption));
            }

            case "ver_horarios_disponibles":
            {
                var fechaStr = GetStr(args, "fecha");
                var dur = GetInt(args, "duracion_min", 30);
                if (!DateOnly.TryParseExact(fechaStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    return ("Formato de fecha inválido. Usa YYYY-MM-DD.", false, false, null);

                var slots = await _availability.GetAvailableSlotsAsync(tenant.Id, date, dur, ct);
                if (slots.Count == 0)
                    return ($"No hay horarios disponibles para el {date:yyyy-MM-dd}.", false, false, null);

                return ($"Horarios disponibles para {date:yyyy-MM-dd}: {string.Join(", ", slots.Take(16).Select(s => s.StartLocal))}", false, false, null);
            }

            case "agendar_cita":
            {
                var fechaStr = GetStr(args, "fecha");
                var horaStr = GetStr(args, "hora");
                var servicio = GetStr(args, "servicio", "Cita");
                var dur = Math.Clamp(GetInt(args, "duracion_min", 30), 15, 240);
                var notas = GetStr(args, "notas");

                if (!DateOnly.TryParseExact(fechaStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    || !TimeOnly.TryParseExact(horaStr, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                {
                    return ("Fecha u hora inválida. Usa YYYY-MM-DD y HH:mm (24h).", false, false, null);
                }

                var startLocal = date.ToDateTime(time);
                var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified), tz);
                var endUtc = startUtc.AddMinutes(dur);

                if (!await _availability.IsSlotAvailableAsync(tenant.Id, startUtc, endUtc, ct))
                    return ($"El horario {fechaStr} {horaStr} ya está ocupado. Consulta otros huecos con ver_horarios_disponibles.", false, false, null);

                var catalogMatch = await _db.CatalogItems
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(i => i.TenantId == tenant.Id && i.IsActive && i.Name.ToLower().Contains(servicio.ToLower()), ct);

                var appt = new Appointment
                {
                    TenantId = tenant.Id,
                    ContactId = contact.Id,
                    CatalogItemId = catalogMatch?.Id,
                    Title = servicio,
                    StartUtc = startUtc,
                    EndUtc = endUtc,
                    Status = AppointmentStatus.Confirmada,
                    Notes = notas
                };
                _db.Appointments.Add(appt);
                contact.Stage = "Cita Agendada";
                await _db.SaveChangesAsync(ct);

                return ($"Cita confirmada (ID {appt.Id.ToString()[..8]}) para {fechaStr} a las {horaStr} ({dur} min): {servicio}.", false, true, null);
            }

            case "actualizar_lead":
            {
                var nombre = GetStr(args, "nombre").Trim();
                var etapa = GetStr(args, "etapa").Trim();
                var notas = GetStr(args, "notas").Trim();

                if (!string.IsNullOrWhiteSpace(nombre)) contact.Name = nombre;
                if (!string.IsNullOrWhiteSpace(etapa)) contact.Stage = etapa;
                if (!string.IsNullOrWhiteSpace(notas))
                    contact.Notes = string.IsNullOrWhiteSpace(contact.Notes) ? notas : $"{contact.Notes} | {notas}";

                await _db.SaveChangesAsync(ct);
                return ("Datos del lead actualizados correctamente.", false, false, null);
            }

            case "solicitar_humano":
            {
                var motivo = GetStr(args, "motivo", "Solicitado por el cliente");
                contact.BotPaused = true;
                contact.Notes = string.IsNullOrWhiteSpace(contact.Notes)
                    ? $"[Escalado a humano]: {motivo}"
                    : $"{contact.Notes} | [Escalado a humano]: {motivo}";
                await _db.SaveChangesAsync(ct);
                return ("Bot pausado en esta conversación. Un agente humano del negocio tomará el chat.", true, false, null);
            }

            default:
                return ($"Herramienta desconocida: {fnName}", false, false, null);
        }
    }
}
