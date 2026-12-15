using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace AsistenteNegocios.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    private readonly ITenantContext _tenantContext;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AiConfig> AiConfigs => Set<AiConfig>();
    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Tenant>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(80).IsRequired();
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.Property(x => x.EvolutionInstanceName).HasMaxLength(100);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(180).IsRequired();
            e.Property(x => x.FullName).HasMaxLength(140).IsRequired();
            e.HasOne(x => x.Tenant)
                .WithMany(t => t.Users)
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiConfig>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TenantId).IsUnique();
            e.HasOne(x => x.Tenant)
                .WithOne(t => t.AiConfig)
                .HasForeignKey<AiConfig>(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => _tenantContext.IsSuperAdmin || (_tenantContext.TenantId.HasValue && x.TenantId == _tenantContext.TenantId.Value));
        });

        modelBuilder.Entity<CatalogItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.Category });
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Name).HasMaxLength(180).IsRequired();
            e.Property(x => x.Category).HasMaxLength(80);
            e.Property(x => x.Currency).HasMaxLength(12);
            e.HasOne(x => x.Tenant)
                .WithMany(t => t.CatalogItems)
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => _tenantContext.IsSuperAdmin || (_tenantContext.TenantId.HasValue && x.TenantId == _tenantContext.TenantId.Value));
        });

        modelBuilder.Entity<Contact>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.WhatsAppJid }).IsUnique();
            e.Property(x => x.WhatsAppJid).HasMaxLength(120).IsRequired();
            e.Property(x => x.Name).HasMaxLength(140);
            e.Property(x => x.Stage).HasMaxLength(50);
            e.HasOne(x => x.Tenant)
                .WithMany(t => t.Contacts)
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => _tenantContext.IsSuperAdmin || (_tenantContext.TenantId.HasValue && x.TenantId == _tenantContext.TenantId.Value));
        });

        modelBuilder.Entity<Message>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.ContactId, x.CreatedAtUtc });
            e.HasOne(x => x.Contact)
                .WithMany(c => c.Messages)
                .HasForeignKey(x => x.ContactId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => _tenantContext.IsSuperAdmin || (_tenantContext.TenantId.HasValue && x.TenantId == _tenantContext.TenantId.Value));
        });

        modelBuilder.Entity<Appointment>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.StartUtc });
            e.HasOne(x => x.Tenant)
                .WithMany(t => t.Appointments)
                .HasForeignKey(x => x.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Contact)
                .WithMany(c => c.Appointments)
                .HasForeignKey(x => x.ContactId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.CatalogItem)
                .WithMany()
                .HasForeignKey(x => x.CatalogItemId)
                .OnDelete(DeleteBehavior.NoAction);
            e.HasQueryFilter(x => _tenantContext.IsSuperAdmin || (_tenantContext.TenantId.HasValue && x.TenantId == _tenantContext.TenantId.Value));
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TenantId, x.CreatedAtUtc });
            e.Property(x => x.Action).HasMaxLength(80).IsRequired();
            e.HasQueryFilter(x => _tenantContext.IsSuperAdmin || (_tenantContext.TenantId.HasValue && x.TenantId == _tenantContext.TenantId.Value));
        });
    }
}
