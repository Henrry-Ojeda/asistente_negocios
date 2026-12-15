using System.Security.Claims;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Core.Interfaces;

namespace AsistenteNegocios.Api.Middleware;

public class TenantResolutionMiddleware
{
    private readonly RequestDelegate _next;

    public TenantResolutionMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext)
    {
        if (context.User?.Identity?.IsAuthenticated == true)
        {
            var role = context.User.FindFirstValue(ClaimTypes.Role);
            var isSuperAdmin = string.Equals(role, nameof(UserRole.SuperAdmin), StringComparison.OrdinalIgnoreCase);

            Guid? tenantId = null;
            var claimTenant = context.User.FindFirstValue("tenant_id");
            if (Guid.TryParse(claimTenant, out var parsedClaim))
                tenantId = parsedClaim;

            // SuperAdmin puede inspeccionar un negocio específico enviando X-Tenant-Id
            if (isSuperAdmin && context.Request.Headers.TryGetValue("X-Tenant-Id", out var hdr) && Guid.TryParse(hdr, out var hdrTenant))
            {
                tenantContext.SetTenant(hdrTenant, isSuperAdmin: false);
            }
            else
            {
                tenantContext.SetTenant(tenantId, isSuperAdmin);
            }
        }

        await _next(context);
    }
}
