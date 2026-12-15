using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Core.Interfaces;
using AsistenteNegocios.Core.Templates;
using AsistenteNegocios.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AsistenteNegocios.Infrastructure.Services;

public record CreateTenantRequest(
    string BusinessName,
    BusinessType BusinessType,
    string OwnerName,
    string OwnerEmail,
    string OwnerPassword,
    string Phone = "",
    string WhatsAppAutomationPhone = "",
    string GeminiApiKey = "",
    string Address = "",
    string TimeZoneId = "America/Caracas"
);

public class TenantProvisioningService
{
    private readonly AppDbContext _db;
    private readonly SecretProtector _protector;

    public TenantProvisioningService(AppDbContext db, SecretProtector protector)
    {
        _db = db;
        _protector = protector;
    }

    public static string Slugify(string input)
    {
        var s = Regex.Replace((input ?? "negocio").Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return string.IsNullOrWhiteSpace(s) ? "negocio" : s[..Math.Min(s.Length, 48)];
    }

    public async Task<(Tenant Tenant, AppUser AdminUser)> CreateTenantWithTemplateAsync(CreateTenantRequest req, CancellationToken ct = default)
    {
        var baseSlug = Slugify(req.BusinessName);
        var slug = baseSlug;
        var suffix = 1;
        while (await _db.Tenants.AnyAsync(t => t.Slug == slug, ct))
        {
            slug = $"{baseSlug}-{++suffix}";
        }

        var emailNorm = req.OwnerEmail.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == emailNorm, ct))
            throw new InvalidOperationException($"Ya existe un usuario con el correo '{emailNorm}'.");

        var tpl = BusinessTemplates.Get(req.BusinessType);
        var tenant = new Tenant
        {
            Name = req.BusinessName.Trim(),
            Slug = slug,
            BusinessType = req.BusinessType,
            Phone = req.Phone.Trim(),
            WhatsAppAutomationPhone = (req.WhatsAppAutomationPhone ?? "").Trim(),
            Address = req.Address.Trim(),
            TimeZoneId = string.IsNullOrWhiteSpace(req.TimeZoneId) ? "America/Caracas" : req.TimeZoneId.Trim(),
            EvolutionInstanceName = $"asistente_{slug.Replace("-", "_")}",
            WebhookSecret = SecretProtector.GenerateWebhookSecret(),
            PrimaryColor = tpl.PrimaryColor,
            BackgroundColor = tpl.BackgroundColor,
            SurfaceColor = tpl.SurfaceColor,
            AccentColor = tpl.AccentColor,
            IsActive = true
        };

        var rawGeminiKey = (req.GeminiApiKey ?? "").Trim();
        var aiConfig = new AiConfig
        {
            TenantId = tenant.Id,
            AssistantName = tpl.DefaultAssistantName,
            Tone = tpl.DefaultTone,
            SystemPrompt = tpl.SystemPrompt,
            BusinessHoursJson = tpl.DefaultBusinessHoursJson,
            GeminiApiKeyEncrypted = string.IsNullOrWhiteSpace(rawGeminiKey) ? "" : _protector.Encrypt(rawGeminiKey),
            GeminiKeyHint = string.IsNullOrWhiteSpace(rawGeminiKey) ? "" : SecretProtector.MaskKey(rawGeminiKey),
            IsBotEnabled = true
        };

        var user = new AppUser
        {
            TenantId = tenant.Id,
            FullName = req.OwnerName.Trim(),
            Email = emailNorm,
            PasswordHash = PasswordHasher.Hash(req.OwnerPassword),
            Role = UserRole.TenantAdmin,
            IsActive = true
        };

        _db.Tenants.Add(tenant);
        _db.AiConfigs.Add(aiConfig);
        _db.Users.Add(user);

        foreach (var item in tpl.SampleCatalog)
        {
            _db.CatalogItems.Add(new CatalogItem
            {
                TenantId = tenant.Id,
                Name = item.Name,
                Category = item.Category,
                Description = item.Description,
                Price = item.Price,
                Currency = "USD",
                DurationMinutes = item.DurationMinutes,
                Stock = item.Stock,
                AttributesJson = item.AttributesJson,
                IsActive = true
            });
        }

        await _db.SaveChangesAsync(ct);
        return (tenant, user);
    }
}

public record TimeSlotDto(string StartLocal, string EndLocal, DateTime StartUtc, DateTime EndUtc);

public class AvailabilityService
{
    private readonly AppDbContext _db;

    public AvailabilityService(AppDbContext db) => _db = db;

    public static TimeZoneInfo ResolveTimeZone(string? tzId)
    {
        if (!string.IsNullOrWhiteSpace(tzId))
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(tzId); } catch { }
            if (tzId.Contains("Caracas", StringComparison.OrdinalIgnoreCase))
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById("Venezuela Standard Time"); } catch { }
            }
        }
        return TimeZoneInfo.CreateCustomTimeZone("VET", TimeSpan.FromHours(-4), "Venezuela (UTC-4)", "VET");
    }

    public async Task<List<TimeSlotDto>> GetAvailableSlotsAsync(
        Guid tenantId,
        DateOnly localDate,
        int durationMinutes = 30,
        CancellationToken ct = default)
    {
        durationMinutes = Math.Clamp(durationMinutes, 15, 240);
        var tenant = await _db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null) return new();

        var aiConfig = await _db.AiConfigs.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.TenantId == tenantId, ct);
        var tz = ResolveTimeZone(tenant.TimeZoneId);

        var dayKey = localDate.DayOfWeek switch
        {
            DayOfWeek.Monday => "mon",
            DayOfWeek.Tuesday => "tue",
            DayOfWeek.Wednesday => "wed",
            DayOfWeek.Thursday => "thu",
            DayOfWeek.Friday => "fri",
            DayOfWeek.Saturday => "sat",
            _ => "sun"
        };

        var range = "09:00-18:00";
        if (!string.IsNullOrWhiteSpace(aiConfig?.BusinessHoursJson))
        {
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(aiConfig.BusinessHoursJson);
                if (dict != null && dict.TryGetValue(dayKey, out var configured))
                    range = configured;
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(range) || range.Equals("closed", StringComparison.OrdinalIgnoreCase))
            return new();

        var parts = range.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length != 2
            || !TimeOnly.TryParseExact(parts[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var openTime)
            || !TimeOnly.TryParseExact(parts[1], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var closeTime))
        {
            openTime = new TimeOnly(9, 0);
            closeTime = new TimeOnly(18, 0);
        }

        var dayStartLocal = localDate.ToDateTime(openTime);
        var dayEndLocal = localDate.ToDateTime(closeTime);
        var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(dayStartLocal, DateTimeKind.Unspecified), tz);
        var dayEndUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(dayEndLocal, DateTimeKind.Unspecified), tz);

        var busy = await _db.Appointments
            .IgnoreQueryFilters()
            .Where(a => a.TenantId == tenantId
                && a.Status != AppointmentStatus.Cancelada
                && a.StartUtc < dayEndUtc
                && a.EndUtc > dayStartUtc)
            .Select(a => new { a.StartUtc, a.EndUtc })
            .ToListAsync(ct);

        var nowUtc = DateTime.UtcNow;
        var slots = new List<TimeSlotDto>();
        var step = TimeSpan.FromMinutes(30);
        var dur = TimeSpan.FromMinutes(durationMinutes);

        for (var cursorLocal = dayStartLocal; cursorLocal.Add(dur) <= dayEndLocal; cursorLocal = cursorLocal.Add(step))
        {
            var slotStartUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(cursorLocal, DateTimeKind.Unspecified), tz);
            var slotEndUtc = slotStartUtc.Add(dur);

            if (slotStartUtc <= nowUtc.AddMinutes(10))
                continue;

            var overlaps = busy.Any(b => slotStartUtc < b.EndUtc && slotEndUtc > b.StartUtc);
            if (!overlaps)
            {
                slots.Add(new TimeSlotDto(
                    cursorLocal.ToString("HH:mm"),
                    cursorLocal.Add(dur).ToString("HH:mm"),
                    slotStartUtc,
                    slotEndUtc));
            }
        }

        return slots;
    }

    public async Task<bool> IsSlotAvailableAsync(Guid tenantId, DateTime startUtc, DateTime endUtc, CancellationToken ct = default)
    {
        return !await _db.Appointments
            .IgnoreQueryFilters()
            .AnyAsync(a => a.TenantId == tenantId
                && a.Status != AppointmentStatus.Cancelada
                && startUtc < a.EndUtc
                && endUtc > a.StartUtc, ct);
    }
}

public static class DatabaseSeeder
{
    public static async Task SeedAsync(AppDbContext db, ITenantContext tenantContext, string superAdminEmail, string superAdminPassword)
    {
        tenantContext.SetTenant(null, isSuperAdmin: true);
        var emailNorm = superAdminEmail.Trim().ToLowerInvariant();
        if (!await db.Users.AnyAsync(u => u.Email == emailNorm))
        {
            db.Users.Add(new AppUser
            {
                TenantId = null,
                FullName = "Super Administrador",
                Email = emailNorm,
                PasswordHash = PasswordHasher.Hash(superAdminPassword),
                Role = UserRole.SuperAdmin,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }
    }
}
