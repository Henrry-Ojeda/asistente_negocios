using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Infrastructure.Persistence;
using AsistenteNegocios.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AsistenteNegocios.Tests;

public class MultiTenantAndBookingTests
{
    private static (AppDbContext Db, TenantContext Ctx) CreateInMemoryDb(string dbName)
    {
        var ctx = new TenantContext();
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return (new AppDbContext(opts, ctx), ctx);
    }

    [Fact]
    public async Task MultiTenantIsolation_GlobalQueryFilter_PreventsCrossTenantDataLeak()
    {
        var (db, ctx) = CreateInMemoryDb(nameof(MultiTenantIsolation_GlobalQueryFilter_PreventsCrossTenantDataLeak));
        ctx.SetTenant(null, isSuperAdmin: true);

        var protector = new SecretProtector("test-master-secret-key-2026");
        var prov = new TenantProvisioningService(db, protector);
        var (barber, barberAdmin) = await prov.CreateTenantWithTemplateAsync(new CreateTenantRequest(
            "Barbería El Clásico", BusinessType.Barbershop, "Luis", "luis@barber.com", "Pass123!"));
        var (realty, _) = await prov.CreateTenantWithTemplateAsync(new CreateTenantRequest(
            "Inmobiliaria Norte", BusinessType.RealEstate, "Ana", "ana@realty.com", "Pass123!"));

        Assert.True(PasswordHasher.Verify("Pass123!", barberAdmin.PasswordHash));
        Assert.False(PasswordHasher.Verify("WrongPass", barberAdmin.PasswordHash));

        // Cambiar contexto a Barbería: solo debe ver sus propios ítems de catálogo
        ctx.SetTenant(barber.Id, isSuperAdmin: false);
        var barberItems = await db.CatalogItems.ToListAsync();
        Assert.NotEmpty(barberItems);
        Assert.All(barberItems, i => Assert.Equal(barber.Id, i.TenantId));
        Assert.DoesNotContain(barberItems, i => i.Name.Contains("Apartamento"));

        // Cambiar contexto a Inmobiliaria: solo debe ver propiedades
        ctx.SetTenant(realty.Id, isSuperAdmin: false);
        var realtyItems = await db.CatalogItems.ToListAsync();
        Assert.NotEmpty(realtyItems);
        Assert.All(realtyItems, i => Assert.Equal(realty.Id, i.TenantId));
        Assert.Contains(realtyItems, i => i.Name.Contains("Apartamento"));
    }

    [Fact]
    public async Task AvailabilityService_BlocksOverlappingSlots_AndAllowsFreeSlots()
    {
        var (db, ctx) = CreateInMemoryDb(nameof(AvailabilityService_BlocksOverlappingSlots_AndAllowsFreeSlots));
        ctx.SetTenant(null, isSuperAdmin: true);

        var protector = new SecretProtector("test-master-secret-key-2026");
        var prov = new TenantProvisioningService(db, protector);
        var (salon, _) = await prov.CreateTenantWithTemplateAsync(new CreateTenantRequest(
            "Salón Glam", BusinessType.BeautySalon, "Sofía", "sofia@glam.com", "Pass123!"));

        var contact = new Contact
        {
            TenantId = salon.Id,
            WhatsAppJid = "584121112233@s.whatsapp.net",
            Phone = "584121112233",
            Name = "María"
        };
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();

        // Elegir próximo lunes futuro para garantizar horario 09:00-18:00
        var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));
        while (targetDate.DayOfWeek == DayOfWeek.Sunday || targetDate.DayOfWeek == DayOfWeek.Saturday)
            targetDate = targetDate.AddDays(1);

        var tz = AvailabilityService.ResolveTimeZone(salon.TimeZoneId);
        var startLocal = targetDate.ToDateTime(new TimeOnly(10, 0));
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified), tz);
        var endUtc = startUtc.AddMinutes(60);

        var availability = new AvailabilityService(db);
        Assert.True(await availability.IsSlotAvailableAsync(salon.Id, startUtc, endUtc));

        db.Appointments.Add(new Appointment
        {
            TenantId = salon.Id,
            ContactId = contact.Id,
            Title = "Lavado + Secado",
            StartUtc = startUtc,
            EndUtc = endUtc,
            Status = AppointmentStatus.Confirmada
        });
        await db.SaveChangesAsync();

        // El hueco 10:00-11:00 debe quedar bloqueado, 10:30 también, pero 11:00 debe seguir libre
        Assert.False(await availability.IsSlotAvailableAsync(salon.Id, startUtc, startUtc.AddMinutes(30)));
        Assert.False(await availability.IsSlotAvailableAsync(salon.Id, startUtc.AddMinutes(30), startUtc.AddMinutes(60)));
        Assert.True(await availability.IsSlotAvailableAsync(salon.Id, endUtc, endUtc.AddMinutes(30)));

        var slots = await availability.GetAvailableSlotsAsync(salon.Id, targetDate, 30);
        Assert.DoesNotContain(slots, s => s.StartLocal == "10:00");
        Assert.DoesNotContain(slots, s => s.StartLocal == "10:30");
        Assert.Contains(slots, s => s.StartLocal == "11:00");
    }

    [Fact]
    public async Task SecretProtector_EncryptsTenantGeminiKey_AndGeneratesUniqueWebhookSecrets()
    {
        var (db, ctx) = CreateInMemoryDb(nameof(SecretProtector_EncryptsTenantGeminiKey_AndGeneratesUniqueWebhookSecrets));
        ctx.SetTenant(null, isSuperAdmin: true);

        var protector = new SecretProtector("master-key-prod-123456");
        var wrongProtector = new SecretProtector("other-master-key-999999");
        var prov = new TenantProvisioningService(db, protector);

        const string rawKey = "AIzaSyDemoCompanySecretKey9999";
        var (t1, _) = await prov.CreateTenantWithTemplateAsync(new CreateTenantRequest(
            "Tienda Moda", BusinessType.ClothingStore, "Elena", "elena@moda.com", "Pass123!",
            WhatsAppAutomationPhone: "+584121110000",
            GeminiApiKey: rawKey));

        var (t2, _) = await prov.CreateTenantWithTemplateAsync(new CreateTenantRequest(
            "Clínica Salud", BusinessType.Clinic, "Dr. Juan", "juan@clinica.com", "Pass123!",
            WhatsAppAutomationPhone: "+584142220000"));

        Assert.Equal("+584121110000", t1.WhatsAppAutomationPhone);
        Assert.False(string.IsNullOrWhiteSpace(t1.WebhookSecret));
        Assert.False(string.IsNullOrWhiteSpace(t2.WebhookSecret));
        Assert.NotEqual(t1.WebhookSecret, t2.WebhookSecret);

        var cfg1 = await db.AiConfigs.IgnoreQueryFilters().FirstAsync(c => c.TenantId == t1.Id);
        Assert.NotEqual(rawKey, cfg1.GeminiApiKeyEncrypted);
        Assert.DoesNotContain("AIzaSy", cfg1.GeminiApiKeyEncrypted);
        Assert.Equal(rawKey, protector.Decrypt(cfg1.GeminiApiKeyEncrypted));
        Assert.Equal(string.Empty, wrongProtector.Decrypt(cfg1.GeminiApiKeyEncrypted));
        Assert.Equal("AIza••••9999", cfg1.GeminiKeyHint);
    }
}
