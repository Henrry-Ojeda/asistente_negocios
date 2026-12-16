using System.Globalization;
using System.Security.Claims;
using AsistenteNegocios.Api.Hubs;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Core.Interfaces;
using AsistenteNegocios.Infrastructure.Persistence;
using AsistenteNegocios.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AsistenteNegocios.Api.Controllers;

public record UpdateAiConfigDto(
    string AssistantName,
    string Tone,
    string SystemPrompt,
    string BusinessHoursJson,
    string OutOfHoursMessage,
    string FaqsJson,
    bool IsBotEnabled,
    string MorningSummaryHour,
    int ReminderMinutesBefore,
    string? Phone,
    string? WhatsAppAutomationPhone,
    string? OwnerWhatsAppJid,
    string? Address,
    string? GeminiApiKey,
    bool ClearGeminiApiKey,
    string? GeminiModel,
    int? DataRetentionDays,
    string? PrivacyNotice,
    string? PrimaryColor,
    string? BackgroundColor,
    string? SurfaceColor,
    string? AccentColor,
    string? LogoUrl
);

public record CatalogItemDto(
    string Name,
    string Category,
    string Description,
    decimal Price,
    string Currency = "USD",
    int? DurationMinutes = null,
    int? Stock = null,
    string ImageUrl = "",
    string AttributesJson = "{}",
    bool IsActive = true
);

public record UpdateContactDto(string? Name, string? Stage, string? Notes, string? Tags, bool? BotPaused);
public record SendHumanMessageDto(string Text);
public record SimulateChatDto(string Message, string? ContactName);
public record CreateAppointmentDto(Guid ContactId, Guid? CatalogItemId, string Title, string StaffName, DateTime StartUtc, int DurationMinutes = 30, string Notes = "");
public record UpdateAppointmentStatusDto(AppointmentStatus Status);

[ApiController]
[Authorize]
[Route("api")]
public class BusinessController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ITenantContext _tenantCtx;
    private readonly AvailabilityService _availability;
    private readonly EvolutionApiClient _evolution;
    private readonly GeminiAssistantService _ai;
    private readonly SecretProtector _protector;
    private readonly TenantProvisioningService _provisioning;
    private readonly IHubContext<InboxHub> _hub;
    private readonly IConfiguration _config;

    public BusinessController(
        AppDbContext db,
        ITenantContext tenantCtx,
        AvailabilityService availability,
        EvolutionApiClient evolution,
        GeminiAssistantService ai,
        SecretProtector protector,
        TenantProvisioningService provisioning,
        IHubContext<InboxHub> hub,
        IConfiguration config)
    {
        _db = db;
        _tenantCtx = tenantCtx;
        _availability = availability;
        _evolution = evolution;
        _ai = ai;
        _protector = protector;
        _provisioning = provisioning;
        _hub = hub;
        _config = config;
    }

    private Guid RequireTenantId() =>
        _tenantCtx.TenantId ?? throw new UnauthorizedAccessException("Selecciona un negocio activo.");

    private Guid? CurrentUserId() =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;

    private void AddAudit(Guid tenantId, string action, string detail)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            TenantId = tenantId,
            UserId = CurrentUserId(),
            Action = action,
            Detail = detail
        });
    }

    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        var tid = RequireTenantId();
        var todayUtc = DateTime.UtcNow.Date;
        var totalContacts = await _db.Contacts.CountAsync(ct);
        var activeCatalog = await _db.CatalogItems.CountAsync(c => c.IsActive, ct);
        var todayMessages = await _db.Messages.CountAsync(m => m.CreatedAtUtc >= todayUtc, ct);
        var aiMessages = await _db.Messages.CountAsync(m => m.Sender == MessageSender.Ai && m.CreatedAtUtc >= todayUtc, ct);
        var upcomingAppts = await _db.Appointments
            .CountAsync(a => a.Status != AppointmentStatus.Cancelada && a.StartUtc >= DateTime.UtcNow, ct);
        var pausedChats = await _db.Contacts.CountAsync(c => c.BotPaused, ct);

        return Ok(new
        {
            tenantId = tid,
            totalContacts,
            activeCatalog,
            todayMessages,
            aiMessages,
            upcomingAppts,
            pausedChats
        });
    }

    [HttpGet("ai-config")]
    public async Task<IActionResult> GetAiConfig(CancellationToken ct)
    {
        var tid = RequireTenantId();
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tid, ct);
        var cfg = await _db.AiConfigs.FirstOrDefaultAsync(ct);
        if (tenant is null || cfg is null) return NotFound();

        return Ok(new
        {
            cfg.Id,
            cfg.AssistantName,
            cfg.Tone,
            cfg.SystemPrompt,
            cfg.BusinessHoursJson,
            cfg.OutOfHoursMessage,
            cfg.FaqsJson,
            cfg.IsBotEnabled,
            cfg.MorningSummaryHour,
            cfg.ReminderMinutesBefore,
            HasCustomGeminiKey = !string.IsNullOrWhiteSpace(cfg.GeminiApiKeyEncrypted),
            cfg.GeminiKeyHint,
            cfg.GeminiModel,
            tenant.Name,
            tenant.Slug,
            BusinessType = tenant.BusinessType.ToString(),
            tenant.Phone,
            tenant.WhatsAppAutomationPhone,
            tenant.OwnerWhatsAppJid,
            tenant.Address,
            tenant.TimeZoneId,
            tenant.EvolutionInstanceName,
            tenant.DataRetentionDays,
            tenant.PrivacyNotice,
            tenant.PrimaryColor,
            tenant.BackgroundColor,
            tenant.SurfaceColor,
            tenant.AccentColor,
            tenant.LogoUrl,
            WebhookProtected = !string.IsNullOrWhiteSpace(tenant.WebhookSecret)
        });
    }

    [HttpPut("ai-config")]
    public async Task<IActionResult> UpdateAiConfig([FromBody] UpdateAiConfigDto dto, CancellationToken ct)
    {
        var tid = RequireTenantId();
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tid, ct);
        var cfg = await _db.AiConfigs.FirstOrDefaultAsync(ct);
        if (tenant is null || cfg is null) return NotFound();

        cfg.AssistantName = dto.AssistantName.Trim();
        cfg.Tone = dto.Tone.Trim();
        cfg.SystemPrompt = dto.SystemPrompt;
        cfg.BusinessHoursJson = dto.BusinessHoursJson;
        cfg.OutOfHoursMessage = dto.OutOfHoursMessage;
        cfg.FaqsJson = dto.FaqsJson;
        cfg.IsBotEnabled = dto.IsBotEnabled;
        cfg.MorningSummaryHour = dto.MorningSummaryHour;
        cfg.ReminderMinutesBefore = Math.Clamp(dto.ReminderMinutesBefore, 15, 1440);
        cfg.UpdatedAtUtc = DateTime.UtcNow;

        if (dto.ClearGeminiApiKey)
        {
            cfg.GeminiApiKeyEncrypted = string.Empty;
            cfg.GeminiKeyHint = string.Empty;
            AddAudit(tid, "GEMINI_KEY_CLEARED", "Se eliminó la API Key propia de Gemini.");
        }
        else if (!string.IsNullOrWhiteSpace(dto.GeminiApiKey))
        {
            cfg.GeminiApiKeyEncrypted = _protector.Encrypt(dto.GeminiApiKey);
            cfg.GeminiKeyHint = SecretProtector.MaskKey(dto.GeminiApiKey);
            AddAudit(tid, "GEMINI_KEY_UPDATED", $"API Key propia actualizada ({cfg.GeminiKeyHint}).");
        }

        if (dto.GeminiModel != null) cfg.GeminiModel = dto.GeminiModel.Trim();
        if (dto.Phone != null) tenant.Phone = dto.Phone.Trim();
        if (dto.WhatsAppAutomationPhone != null) tenant.WhatsAppAutomationPhone = dto.WhatsAppAutomationPhone.Trim();
        if (dto.OwnerWhatsAppJid != null) tenant.OwnerWhatsAppJid = dto.OwnerWhatsAppJid.Trim();
        if (dto.Address != null) tenant.Address = dto.Address.Trim();
        if (dto.DataRetentionDays.HasValue) tenant.DataRetentionDays = Math.Clamp(dto.DataRetentionDays.Value, 7, 3650);
        if (dto.PrivacyNotice != null) tenant.PrivacyNotice = dto.PrivacyNotice.Trim();
        if (!string.IsNullOrWhiteSpace(dto.PrimaryColor)) tenant.PrimaryColor = dto.PrimaryColor.Trim();
        if (!string.IsNullOrWhiteSpace(dto.BackgroundColor)) tenant.BackgroundColor = dto.BackgroundColor.Trim();
        if (!string.IsNullOrWhiteSpace(dto.SurfaceColor)) tenant.SurfaceColor = dto.SurfaceColor.Trim();
        if (!string.IsNullOrWhiteSpace(dto.AccentColor)) tenant.AccentColor = dto.AccentColor.Trim();
        if (dto.LogoUrl != null) tenant.LogoUrl = dto.LogoUrl.Trim();

        AddAudit(tid, "CONFIG_UPDATED", $"Actualización de configuración IA/Privacidad (Bot activo: {cfg.IsBotEnabled}).");
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true, hasCustomGeminiKey = !string.IsNullOrWhiteSpace(cfg.GeminiApiKeyEncrypted), geminiKeyHint = cfg.GeminiKeyHint });
    }

    // --- CATÁLOGO ---
    [HttpGet("catalog")]
    public async Task<IActionResult> ListCatalog(CancellationToken ct)
    {
        RequireTenantId();
        var items = await _db.CatalogItems.OrderBy(i => i.Category).ThenBy(i => i.Name).ToListAsync(ct);
        return Ok(items);
    }

    [HttpPost("catalog")]
    public async Task<IActionResult> CreateCatalogItem([FromBody] CatalogItemDto dto, CancellationToken ct)
    {
        var tid = RequireTenantId();
        var item = new CatalogItem
        {
            TenantId = tid,
            Name = dto.Name.Trim(),
            Category = string.IsNullOrWhiteSpace(dto.Category) ? "General" : dto.Category.Trim(),
            Description = dto.Description ?? "",
            Price = dto.Price,
            Currency = string.IsNullOrWhiteSpace(dto.Currency) ? "USD" : dto.Currency.Trim(),
            DurationMinutes = dto.DurationMinutes,
            Stock = dto.Stock,
            ImageUrl = dto.ImageUrl ?? "",
            AttributesJson = string.IsNullOrWhiteSpace(dto.AttributesJson) ? "{}" : dto.AttributesJson,
            IsActive = dto.IsActive
        };
        _db.CatalogItems.Add(item);
        await _db.SaveChangesAsync(ct);
        return Ok(item);
    }

    [HttpPut("catalog/{id:guid}")]
    public async Task<IActionResult> UpdateCatalogItem(Guid id, [FromBody] CatalogItemDto dto, CancellationToken ct)
    {
        RequireTenantId();
        var item = await _db.CatalogItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return NotFound();

        item.Name = dto.Name.Trim();
        item.Category = dto.Category.Trim();
        item.Description = dto.Description ?? "";
        item.Price = dto.Price;
        item.Currency = dto.Currency;
        item.DurationMinutes = dto.DurationMinutes;
        item.Stock = dto.Stock;
        item.ImageUrl = dto.ImageUrl ?? "";
        item.AttributesJson = string.IsNullOrWhiteSpace(dto.AttributesJson) ? "{}" : dto.AttributesJson;
        item.IsActive = dto.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(item);
    }

    [HttpDelete("catalog/{id:guid}")]
    public async Task<IActionResult> DeleteCatalogItem(Guid id, CancellationToken ct)
    {
        RequireTenantId();
        var item = await _db.CatalogItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return NotFound();
        _db.CatalogItems.Remove(item);
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true });
    }

    // --- SUBIDA DE FOTOS (CORTES, PROPIEDADES, ROPA, LOGO) ---
    [HttpPost("media/upload")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UploadMedia([FromForm] IFormFile file, CancellationToken ct)
    {
        var tid = RequireTenantId();
        if (file is null || file.Length == 0)
            return BadRequest(new { message = "Selecciona una imagen válida." });
        if (file.Length > 5 * 1024 * 1024)
            return BadRequest(new { message = "La imagen supera el máximo de 5 MB." });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = new HashSet<string> { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
        if (!allowed.Contains(ext))
            return BadRequest(new { message = "Formato no soportado. Usa JPG, PNG o WEBP." });

        var uploadsRoot = Path.Combine(Directory.GetCurrentDirectory(), "uploads", tid.ToString("N"));
        Directory.CreateDirectory(uploadsRoot);
        var fileName = $"{Guid.NewGuid():N}{ext}";
        var fullPath = Path.Combine(uploadsRoot, fileName);

        await using (var stream = System.IO.File.Create(fullPath))
        {
            await file.CopyToAsync(stream, ct);
        }

        var relativeUrl = $"/uploads/{tid:N}/{fileName}";
        AddAudit(tid, "MEDIA_UPLOADED", $"Imagen subida ({file.FileName}, {file.Length / 1024} KB).");
        await _db.SaveChangesAsync(ct);

        return Ok(new { url = relativeUrl, fileName });
    }

    // --- CONTACTOS / CRM / CHATS ---
    [HttpGet("contacts")]
    public async Task<IActionResult> ListContacts(CancellationToken ct)
    {
        RequireTenantId();
        var contacts = await _db.Contacts
            .OrderByDescending(c => c.LastInteractionUtc)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Phone,
                c.WhatsAppJid,
                c.Stage,
                c.Notes,
                c.Tags,
                c.BotPaused,
                c.LastInteractionUtc,
                LastMessage = c.Messages.OrderByDescending(m => m.CreatedAtUtc).Select(m => m.Content).FirstOrDefault() ?? ""
            })
            .ToListAsync(ct);
        return Ok(contacts);
    }

    [HttpPatch("contacts/{id:guid}")]
    public async Task<IActionResult> UpdateContact(Guid id, [FromBody] UpdateContactDto dto, CancellationToken ct)
    {
        RequireTenantId();
        var c = await _db.Contacts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();

        if (dto.Name != null) c.Name = dto.Name.Trim();
        if (dto.Stage != null) c.Stage = dto.Stage.Trim();
        if (dto.Notes != null) c.Notes = dto.Notes;
        if (dto.Tags != null) c.Tags = dto.Tags;
        if (dto.BotPaused.HasValue) c.BotPaused = dto.BotPaused.Value;
        await _db.SaveChangesAsync(ct);
        return Ok(c);
    }

    [HttpDelete("contacts/{id:guid}")]
    public async Task<IActionResult> DeleteContactPrivacy(Guid id, CancellationToken ct)
    {
        var tid = RequireTenantId();
        var c = await _db.Contacts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return NotFound();
        var label = $"{c.Name} ({c.Phone})";
        _db.Contacts.Remove(c);
        AddAudit(tid, "CONTACT_ERASED", $"Derecho al olvido: borrado contacto, mensajes y citas de {label}.");
        await _db.SaveChangesAsync(ct);
        return Ok(new { ok = true });
    }

    [HttpGet("security/audit")]
    public async Task<IActionResult> GetAuditLogs(CancellationToken ct)
    {
        RequireTenantId();
        var logs = await _db.AuditLogs
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(40)
            .Select(a => new { a.Id, a.Action, a.Detail, a.CreatedAtUtc })
            .ToListAsync(ct);
        return Ok(logs);
    }

    [HttpGet("contacts/{id:guid}/messages")]
    public async Task<IActionResult> GetMessages(Guid id, CancellationToken ct)
    {
        RequireTenantId();
        var msgs = await _db.Messages
            .Where(m => m.ContactId == id)
            .OrderBy(m => m.CreatedAtUtc)
            .Take(100)
            .Select(m => new { m.Id, m.ContactId, Sender = m.Sender.ToString(), m.Content, m.MediaType, m.CreatedAtUtc })
            .ToListAsync(ct);
        return Ok(msgs);
    }

    [HttpPost("contacts/{id:guid}/messages")]
    public async Task<IActionResult> SendHumanMessage(Guid id, [FromBody] SendHumanMessageDto dto, CancellationToken ct)
    {
        var tid = RequireTenantId();
        if (string.IsNullOrWhiteSpace(dto.Text)) return BadRequest(new { message = "Mensaje vacío." });

        var contact = await _db.Contacts.FirstOrDefaultAsync(c => c.Id == id, ct);
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tid, ct);
        if (contact is null || tenant is null) return NotFound();

        // Al responder un humano, pausamos el bot automáticamente (Takeover)
        contact.BotPaused = true;
        contact.LastInteractionUtc = DateTime.UtcNow;

        var msg = new Message
        {
            TenantId = tid,
            ContactId = contact.Id,
            Sender = MessageSender.HumanAgent,
            Content = dto.Text.Trim(),
            MediaType = "text"
        };
        _db.Messages.Add(msg);
        await _db.SaveChangesAsync(ct);

        await _evolution.SendTextAsync(tenant.EvolutionInstanceName, contact.WhatsAppJid, msg.Content, ct);
        await _hub.Clients.Group($"tenant:{tid}").SendAsync("NewMessage", new
        {
            msg.Id,
            msg.ContactId,
            Sender = msg.Sender.ToString(),
            msg.Content,
            msg.CreatedAtUtc
        }, ct);

        return Ok(new { msg.Id, Sender = msg.Sender.ToString(), msg.Content, msg.CreatedAtUtc, contact.BotPaused });
    }

    // --- SIMULADOR DE CHAT IA EN EL PANEL ---
    [HttpPost("chat/simulate")]
    public async Task<IActionResult> SimulateChat([FromBody] SimulateChatDto dto, CancellationToken ct)
    {
        var tid = RequireTenantId();
        if (string.IsNullOrWhiteSpace(dto.Message)) return BadRequest(new { message = "Escribe un mensaje para probar." });

        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tid, ct);
        var cfg = await _db.AiConfigs.FirstOrDefaultAsync(ct);
        if (tenant is null || cfg is null) return NotFound();

        const string simJid = "simulator@web.local";
        var contact = await _db.Contacts.FirstOrDefaultAsync(c => c.WhatsAppJid == simJid, ct);
        if (contact is null)
        {
            contact = new Contact
            {
                TenantId = tid,
                WhatsAppJid = simJid,
                Phone = "Simulador Web",
                Name = string.IsNullOrWhiteSpace(dto.ContactName) ? "Cliente Prueba" : dto.ContactName.Trim(),
                Stage = "Nuevo"
            };
            _db.Contacts.Add(contact);
            await _db.SaveChangesAsync(ct);
        }

        var userMsg = new Message
        {
            TenantId = tid,
            ContactId = contact.Id,
            Sender = MessageSender.Customer,
            Content = dto.Message.Trim()
        };
        _db.Messages.Add(userMsg);
        contact.LastInteractionUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var aiResult = await _ai.GenerateReplyAsync(tenant, cfg, contact, dto.Message.Trim(), null, ct);
        var botMsg = new Message
        {
            TenantId = tid,
            ContactId = contact.Id,
            Sender = MessageSender.Ai,
            Content = aiResult.ReplyText
        };
        _db.Messages.Add(botMsg);
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            contactId = contact.Id,
            reply = aiResult.ReplyText,
            escalated = aiResult.EscalatedToHuman,
            appointmentCreated = aiResult.AppointmentCreated
        });
    }

    // --- CITAS Y DISPONIBILIDAD ---
    [HttpGet("appointments")]
    public async Task<IActionResult> ListAppointments(CancellationToken ct)
    {
        RequireTenantId();
        var list = await _db.Appointments
            .Include(a => a.Contact)
            .OrderByDescending(a => a.StartUtc)
            .Take(100)
            .Select(a => new
            {
                a.Id,
                a.ContactId,
                ContactName = a.Contact != null ? a.Contact.Name : "Cliente",
                ContactPhone = a.Contact != null ? a.Contact.Phone : "",
                a.Title,
                a.StaffName,
                a.StartUtc,
                a.EndUtc,
                Status = a.Status.ToString(),
                a.Notes,
                a.ReminderSent
            })
            .ToListAsync(ct);
        return Ok(list);
    }

    [HttpGet("appointments/slots")]
    public async Task<IActionResult> GetSlots([FromQuery] string date, [FromQuery] int duration = 30, CancellationToken ct = default)
    {
        var tid = RequireTenantId();
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return BadRequest(new { message = "Usa formato YYYY-MM-DD." });

        var slots = await _availability.GetAvailableSlotsAsync(tid, d, duration, ct);
        return Ok(slots);
    }

    [HttpPost("appointments")]
    public async Task<IActionResult> CreateAppointment([FromBody] CreateAppointmentDto dto, CancellationToken ct)
    {
        var tid = RequireTenantId();
        var endUtc = dto.StartUtc.AddMinutes(Math.Clamp(dto.DurationMinutes, 15, 240));
        if (!await _availability.IsSlotAvailableAsync(tid, dto.StartUtc, endUtc, ct))
            return Conflict(new { message = "Ese horario ya está ocupado." });

        var appt = new Appointment
        {
            TenantId = tid,
            ContactId = dto.ContactId,
            CatalogItemId = dto.CatalogItemId,
            Title = dto.Title.Trim(),
            StaffName = dto.StaffName ?? "",
            StartUtc = dto.StartUtc,
            EndUtc = endUtc,
            Status = AppointmentStatus.Confirmada,
            Notes = dto.Notes ?? ""
        };
        _db.Appointments.Add(appt);
        await _db.SaveChangesAsync(ct);
        return Ok(appt);
    }

    [HttpPatch("appointments/{id:guid}/status")]
    public async Task<IActionResult> UpdateAppointmentStatus(Guid id, [FromBody] UpdateAppointmentStatusDto dto, CancellationToken ct)
    {
        RequireTenantId();
        var appt = await _db.Appointments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (appt is null) return NotFound();
        appt.Status = dto.Status;
        await _db.SaveChangesAsync(ct);
        return Ok(new { appt.Id, Status = appt.Status.ToString() });
    }

    // --- WHATSAPP EVOLUTION API ---
    [HttpPost("whatsapp/connect")]
    public async Task<IActionResult> ConnectWhatsApp(CancellationToken ct)
    {
        var tid = RequireTenantId();
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tid, ct);
        if (tenant is null) return NotFound();

        if (string.IsNullOrWhiteSpace(tenant.WebhookSecret))
        {
            tenant.WebhookSecret = SecretProtector.GenerateWebhookSecret();
            await _db.SaveChangesAsync(ct);
        }

        var publicUrl = (_config["PublicBaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
        var webhookUrl = $"{publicUrl}/api/webhooks/evolution/{tenant.Slug}?secret={Uri.EscapeDataString(tenant.WebhookSecret)}";
        var res = await _evolution.CreateOrConnectInstanceAsync(tenant.EvolutionInstanceName, webhookUrl, ct);
        AddAudit(tid, "WHATSAPP_CONNECT", $"Solicitud QR/conexión para línea {tenant.WhatsAppAutomationPhone} ({tenant.EvolutionInstanceName}).");
        await _db.SaveChangesAsync(ct);
        return Ok(new { instance = tenant.EvolutionInstanceName, automationPhone = tenant.WhatsAppAutomationPhone, webhookProtected = true, res.Connected, res.State, res.QrBase64, res.RawError });
    }

    [HttpGet("whatsapp/status")]
    public async Task<IActionResult> WhatsAppStatus(CancellationToken ct)
    {
        var tid = RequireTenantId();
        var tenant = await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tid, ct);
        if (tenant is null) return NotFound();

        var state = await _evolution.GetConnectionStateAsync(tenant.EvolutionInstanceName, ct);
        return Ok(new { instance = tenant.EvolutionInstanceName, state, connected = state.Equals("open", StringComparison.OrdinalIgnoreCase) });
    }

    // --- REPORTES Y ANALÍTICA POR EMPRESA ---
    [HttpGet("reports")]
    public async Task<IActionResult> GetReports([FromQuery] int days = 30, CancellationToken ct = default)
    {
        RequireTenantId();
        days = Math.Clamp(days, 1, 365);
        var sinceUtc = DateTime.UtcNow.AddDays(-days);

        var contacts = await _db.Contacts.ToListAsync(ct);
        var stageCounts = contacts
            .GroupBy(c => string.IsNullOrWhiteSpace(c.Stage) ? "Nuevo" : c.Stage)
            .Select(g => new { stage = g.Key, count = g.Count() })
            .OrderByDescending(x => x.count)
            .ToList();

        var appts = await _db.Appointments
            .Include(a => a.CatalogItem)
            .Where(a => a.CreatedAtUtc >= sinceUtc)
            .ToListAsync(ct);

        var confirmedOrDone = appts.Where(a => a.Status == AppointmentStatus.Confirmada || a.Status == AppointmentStatus.Completada).ToList();
        var estimatedRevenue = confirmedOrDone.Sum(a => a.CatalogItem?.Price ?? 0m);

        var topServices = appts
            .GroupBy(a => a.Title)
            .Select(g => new
            {
                title = g.Key,
                count = g.Count(),
                revenue = g.Where(x => x.Status != AppointmentStatus.Cancelada).Sum(x => x.CatalogItem?.Price ?? 0m)
            })
            .OrderByDescending(x => x.count)
            .Take(8)
            .ToList();

        var msgs = await _db.Messages
            .Where(m => m.CreatedAtUtc >= sinceUtc)
            .GroupBy(m => m.Sender)
            .Select(g => new { sender = g.Key.ToString(), count = g.Count() })
            .ToListAsync(ct);

        var totalMessages = msgs.Sum(x => x.count);
        var aiHandled = msgs.FirstOrDefault(x => x.sender == nameof(MessageSender.Ai))?.count ?? 0;
        var humanHandled = msgs.FirstOrDefault(x => x.sender == nameof(MessageSender.HumanAgent))?.count ?? 0;
        var customerMsgs = msgs.FirstOrDefault(x => x.sender == nameof(MessageSender.Customer))?.count ?? 0;
        var convertedCount = contacts.Count(c => c.Stage is "Cita Agendada" or "Cliente");
        var conversionRate = contacts.Count == 0 ? 0 : Math.Round((double)convertedCount * 100.0 / contacts.Count, 1);

        return Ok(new
        {
            days,
            totalContacts = contacts.Count,
            newContactsPeriod = contacts.Count(c => c.CreatedAtUtc >= sinceUtc),
            conversionRate,
            totalAppointments = appts.Count,
            confirmedAppointments = appts.Count(a => a.Status == AppointmentStatus.Confirmada),
            completedAppointments = appts.Count(a => a.Status == AppointmentStatus.Completada),
            cancelledAppointments = appts.Count(a => a.Status == AppointmentStatus.Cancelada),
            estimatedRevenue,
            totalMessages,
            customerMessages = customerMsgs,
            aiMessages = aiHandled,
            humanMessages = humanHandled,
            stageCounts,
            topServices
        });
    }

    // --- SUPERADMIN: SAAS MANAGER (GESTIÓN DE EMPRESAS) ---
    [Authorize(Roles = "SuperAdmin")]
    [HttpGet("admin/tenants")]
    public async Task<IActionResult> ListAllTenants(CancellationToken ct)
    {
        var list = await _db.Tenants
            .IgnoreQueryFilters()
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.Slug,
                BusinessType = t.BusinessType.ToString(),
                t.Plan,
                t.IsActive,
                t.Phone,
                t.WhatsAppAutomationPhone,
                t.EvolutionInstanceName,
                t.PrimaryColor,
                t.BackgroundColor,
                t.SurfaceColor,
                t.AccentColor,
                HasCustomGeminiKey = t.AiConfig != null && !string.IsNullOrEmpty(t.AiConfig.GeminiApiKeyEncrypted),
                ContactsCount = t.Contacts.Count,
                AppointmentsCount = t.Appointments.Count,
                CatalogCount = t.CatalogItems.Count,
                t.CreatedAtUtc
            })
            .ToListAsync(ct);
        return Ok(list);
    }

    [Authorize(Roles = "SuperAdmin")]
    [HttpPost("admin/tenants")]
    public async Task<IActionResult> AdminCreateTenant([FromBody] CreateTenantRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.BusinessName) || string.IsNullOrWhiteSpace(req.OwnerEmail) || string.IsNullOrWhiteSpace(req.OwnerPassword))
            return BadRequest(new { message = "Completa el nombre del negocio, correo y contraseña del cliente." });

        try
        {
            var (tenant, user) = await _provisioning.CreateTenantWithTemplateAsync(req, ct);
            return Ok(new
            {
                tenant = new
                {
                    tenant.Id,
                    tenant.Name,
                    tenant.Slug,
                    BusinessType = tenant.BusinessType.ToString(),
                    tenant.EvolutionInstanceName,
                    tenant.WhatsAppAutomationPhone,
                    tenant.PrimaryColor
                },
                adminUser = new { user.Id, user.FullName, user.Email }
            });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [Authorize(Roles = "SuperAdmin")]
    [HttpPatch("admin/tenants/{id:guid}/toggle")]
    public async Task<IActionResult> AdminToggleTenant(Guid id, CancellationToken ct)
    {
        var tenant = await _db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == id, ct);
        if (tenant is null) return NotFound();
        tenant.IsActive = !tenant.IsActive;
        await _db.SaveChangesAsync(ct);
        return Ok(new { tenant.Id, tenant.IsActive });
    }
}
