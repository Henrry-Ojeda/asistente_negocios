using AsistenteNegocios.Core.Interfaces;

namespace AsistenteNegocios.Core.Entities;

public enum BusinessType
{
    Barbershop = 0,
    BeautySalon = 1,
    ClothingStore = 2,
    RealEstate = 3,
    Clinic = 4,
    Custom = 5
}

public enum UserRole
{
    SuperAdmin = 0,
    TenantAdmin = 1,
    Staff = 2
}

public enum MessageSender
{
    Customer = 0,
    Ai = 1,
    HumanAgent = 2
}

public enum AppointmentStatus
{
    Pendiente = 0,
    Confirmada = 1,
    Cancelada = 2,
    Completada = 3
}

public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public BusinessType BusinessType { get; set; } = BusinessType.Custom;
    public string Phone { get; set; } = string.Empty;
    public string WhatsAppAutomationPhone { get; set; } = string.Empty;
    public string OwnerWhatsAppJid { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = "America/Caracas";
    public string EvolutionInstanceName { get; set; } = string.Empty;
    public string WebhookSecret { get; set; } = string.Empty;
    public int DataRetentionDays { get; set; } = 90;
    public string PrivacyNotice { get; set; } = "Tus datos se usan únicamente para atender tu consulta y gestionar tus citas con este negocio.";
    public string PrimaryColor { get; set; } = "#4f8cff";
    public string BackgroundColor { get; set; } = "#0b1020";
    public string SurfaceColor { get; set; } = "#131b31";
    public string AccentColor { get; set; } = "#22c55e";
    public string LogoUrl { get; set; } = string.Empty;
    public string Plan { get; set; } = "Pro";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public AiConfig? AiConfig { get; set; }
    public List<AppUser> Users { get; set; } = new();
    public List<CatalogItem> CatalogItems { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<Appointment> Appointments { get; set; } = new();
}

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? TenantId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.TenantAdmin;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
}

public class AiConfig : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string AssistantName { get; set; } = "Asistente Virtual";
    public string Tone { get; set; } = "Amable, profesional y directo";
    public string SystemPrompt { get; set; } = string.Empty;
    public string BusinessHoursJson { get; set; } = "{}";
    public string OutOfHoursMessage { get; set; } = "Gracias por escribirnos. Estamos fuera de horario, pero puedo agendarte una cita o responder dudas básicas.";
    public string FaqsJson { get; set; } = "[]";
    public bool IsBotEnabled { get; set; } = true;
    public string MorningSummaryHour { get; set; } = "08:00";
    public int ReminderMinutesBefore { get; set; } = 120;
    public string GeminiApiKeyEncrypted { get; set; } = string.Empty;
    public string GeminiKeyHint { get; set; } = string.Empty;
    public string GeminiModel { get; set; } = string.Empty;
    public DateTime? LastMorningSummaryDateUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
}

public class CatalogItem : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "General";
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string Currency { get; set; } = "USD";
    public int? DurationMinutes { get; set; }
    public int? Stock { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string AttributesJson { get; set; } = "{}";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
}

public class Contact : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string WhatsAppJid { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Name { get; set; } = "Cliente";
    public string Stage { get; set; } = "Nuevo";
    public string Notes { get; set; } = string.Empty;
    public string Tags { get; set; } = string.Empty;
    public bool BotPaused { get; set; }
    public DateTime LastInteractionUtc { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
    public List<Message> Messages { get; set; } = new();
    public List<Appointment> Appointments { get; set; } = new();
}

public class Message : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ContactId { get; set; }
    public MessageSender Sender { get; set; }
    public string Content { get; set; } = string.Empty;
    public string MediaType { get; set; } = "text";
    public string MediaUrl { get; set; } = string.Empty;
    public string ExternalMessageId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Contact? Contact { get; set; }
}

public class Appointment : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ContactId { get; set; }
    public Guid? CatalogItemId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string StaffName { get; set; } = string.Empty;
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Confirmada;
    public string Notes { get; set; } = string.Empty;
    public bool ReminderSent { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Tenant? Tenant { get; set; }
    public Contact? Contact { get; set; }
    public CatalogItem? CatalogItem { get; set; }
}

public class AuditLog : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
