namespace AsistenteNegocios.Core.Interfaces;

public interface ITenantContext
{
    Guid? TenantId { get; }
    bool IsSuperAdmin { get; }
    void SetTenant(Guid? tenantId, bool isSuperAdmin = false);
}

public interface ITenantEntity
{
    Guid TenantId { get; set; }
}
