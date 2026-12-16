using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Infrastructure.Persistence;
using AsistenteNegocios.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AsistenteNegocios.Api.Services;

public class JwtTokenService
{
    private readonly IConfiguration _config;

    public JwtTokenService(IConfiguration config) => _config = config;

    public string CreateToken(AppUser user, Tenant? tenant)
    {
        var keyStr = _config["Jwt:Key"] ?? "AsistenteNegocios_SuperSecret_DevKey_2026_ChangeInProduction!";
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(keyStr));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role.ToString())
        };

        if (user.TenantId.HasValue)
            claims.Add(new("tenant_id", user.TenantId.Value.ToString()));
        if (tenant != null)
            claims.Add(new("tenant_slug", tenant.Slug));

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"] ?? "AsistenteNegocios",
            audience: _config["Jwt:Audience"] ?? "AsistenteNegociosClients",
            claims: claims,
            expires: DateTime.UtcNow.AddDays(7),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

public class ReminderBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReminderBackgroundService> _logger;

    public ReminderBackgroundService(IServiceScopeFactory scopeFactory, ILogger<ReminderBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessRemindersAndSummariesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error en ciclo de recordatorios/resumen diario");
            }

            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
    }

    private async Task ProcessRemindersAndSummariesAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var evolution = scope.ServiceProvider.GetRequiredService<EvolutionApiClient>();
        if (!evolution.IsConfigured) return;

        var nowUtc = DateTime.UtcNow;

        // 1. Recordatorios de citas próximas
        var tenants = await db.Tenants.IgnoreQueryFilters().Include(t => t.AiConfig).Where(t => t.IsActive).ToListAsync(ct);
        foreach (var tenant in tenants)
        {
            var cfg = tenant.AiConfig;
            if (cfg is null) continue;

            var tz = AvailabilityService.ResolveTimeZone(tenant.TimeZoneId);
            var minsBefore = Math.Clamp(cfg.ReminderMinutesBefore, 15, 1440);
            var windowEnd = nowUtc.AddMinutes(minsBefore);

            var dueAppts = await db.Appointments
                .IgnoreQueryFilters()
                .Include(a => a.Contact)
                .Where(a => a.TenantId == tenant.Id
                    && !a.ReminderSent
                    && a.Status == AppointmentStatus.Confirmada
                    && a.StartUtc > nowUtc
                    && a.StartUtc <= windowEnd)
                .ToListAsync(ct);

            foreach (var appt in dueAppts)
            {
                if (appt.Contact is null || string.IsNullOrWhiteSpace(appt.Contact.WhatsAppJid)) continue;
                var localStart = TimeZoneInfo.ConvertTimeFromUtc(appt.StartUtc, tz);
                var msg = $"⏰ Hola {appt.Contact.Name}, te recordamos tu cita en *{tenant.Name}* hoy a las *{localStart:HH:mm}* ({appt.Title}). ¡Te esperamos!";
                if (await evolution.SendTextAsync(tenant.EvolutionInstanceName, appt.Contact.WhatsAppJid, msg, ct))
                {
                    appt.ReminderSent = true;
                }
            }

            // 2. Resumen matutino diario al dueño del negocio
            if (!string.IsNullOrWhiteSpace(tenant.OwnerWhatsAppJid) && !string.IsNullOrWhiteSpace(cfg.MorningSummaryHour))
            {
                var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);
                var alreadySentToday = cfg.LastMorningSummaryDateUtc.HasValue
                    && TimeZoneInfo.ConvertTimeFromUtc(cfg.LastMorningSummaryDateUtc.Value, tz).Date == nowLocal.Date;

                if (!alreadySentToday && TimeOnly.TryParse(cfg.MorningSummaryHour, out var targetTime)
                    && TimeOnly.FromDateTime(nowLocal) >= targetTime)
                {
                    var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nowLocal.Date, DateTimeKind.Unspecified), tz);
                    var dayEndUtc = dayStartUtc.AddDays(1);

                    var todayAppts = await db.Appointments
                        .IgnoreQueryFilters()
                        .Include(a => a.Contact)
                        .Where(a => a.TenantId == tenant.Id && a.Status != AppointmentStatus.Cancelada && a.StartUtc >= dayStartUtc && a.StartUtc < dayEndUtc)
                        .OrderBy(a => a.StartUtc)
                        .ToListAsync(ct);

                    var newLeads = await db.Contacts
                        .IgnoreQueryFilters()
                        .CountAsync(c => c.TenantId == tenant.Id && c.CreatedAtUtc >= nowUtc.AddDays(-1), ct);

                    var lines = todayAppts.Count == 0
                        ? "• Sin citas agendadas para hoy."
                        : string.Join("\n", todayAppts.Select(a =>
                        {
                            var lt = TimeZoneInfo.ConvertTimeFromUtc(a.StartUtc, tz);
                            return $"• {lt:HH:mm} — {a.Contact?.Name ?? "Cliente"} ({a.Title})";
                        }));

                    var summary = $"☀️ *Resumen Diario — {tenant.Name}* ({nowLocal:dd/MM/yyyy})\n\n*Citas de hoy ({todayAppts.Count}):*\n{lines}\n\n*Nuevos leads (24h):* {newLeads}";
                    if (await evolution.SendTextAsync(tenant.EvolutionInstanceName, tenant.OwnerWhatsAppJid, summary, ct))
                    {
                        cfg.LastMorningSummaryDateUtc = nowUtc;
                    }
                }
            }

            // 3. Privacidad: purga automática de mensajes antiguos según DataRetentionDays del negocio
            if (tenant.DataRetentionDays > 0)
            {
                var cutoff = nowUtc.AddDays(-tenant.DataRetentionDays);
                var oldMsgs = await db.Messages
                    .IgnoreQueryFilters()
                    .Where(m => m.TenantId == tenant.Id && m.CreatedAtUtc < cutoff)
                    .Take(200)
                    .ToListAsync(ct);
                if (oldMsgs.Count > 0)
                    db.Messages.RemoveRange(oldMsgs);
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
