using System.Security.Claims;
using AsistenteNegocios.Api.Services;
using AsistenteNegocios.Core.Entities;
using AsistenteNegocios.Core.Templates;
using AsistenteNegocios.Infrastructure.Persistence;
using AsistenteNegocios.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace AsistenteNegocios.Api.Controllers;

public record LoginDto(string Email, string Password);

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TenantProvisioningService _provisioning;
    private readonly JwtTokenService _jwt;

    public AuthController(AppDbContext db, TenantProvisioningService provisioning, JwtTokenService jwt)
    {
        _db = db;
        _provisioning = provisioning;
        _jwt = jwt;
    }

    [HttpGet("templates")]
    public IActionResult GetTemplates()
    {
        var list = BusinessTemplates.All.Values.Select(t => new
        {
            type = t.Type.ToString(),
            value = (int)t.Type,
            t.Label,
            t.Icon,
            t.DefaultAssistantName,
            t.DefaultTone,
            t.PrimaryColor,
            t.BackgroundColor,
            t.SurfaceColor,
            t.AccentColor,
            sampleCount = t.SampleCatalog.Count
        });
        return Ok(list);
    }

    [EnableRateLimiting("auth")]
    [HttpPost("register-business")]
    public async Task<IActionResult> RegisterBusiness([FromBody] CreateTenantRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.BusinessName) || string.IsNullOrWhiteSpace(req.OwnerEmail) || string.IsNullOrWhiteSpace(req.OwnerPassword))
            return BadRequest(new { message = "Completa el nombre del negocio, correo y contraseña." });

        try
        {
            var (tenant, user) = await _provisioning.CreateTenantWithTemplateAsync(req, ct);
            var token = _jwt.CreateToken(user, tenant);
            return Ok(new
            {
                token,
                user = new { user.Id, user.FullName, user.Email, Role = user.Role.ToString(), user.TenantId },
                tenant = new
                {
                    tenant.Id,
                    tenant.Name,
                    tenant.Slug,
                    BusinessType = tenant.BusinessType.ToString(),
                    tenant.EvolutionInstanceName,
                    tenant.PrimaryColor,
                    tenant.BackgroundColor,
                    tenant.SurfaceColor,
                    tenant.AccentColor,
                    tenant.LogoUrl
                }
            });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginDto dto, CancellationToken ct)
    {
        var emailNorm = (dto.Email ?? "").Trim().ToLowerInvariant();
        var user = await _db.Users.Include(u => u.Tenant).FirstOrDefaultAsync(u => u.Email == emailNorm && u.IsActive, ct);
        if (user is null || !PasswordHasher.Verify(dto.Password ?? "", user.PasswordHash))
            return Unauthorized(new { message = "Correo o contraseña incorrectos." });

        var token = _jwt.CreateToken(user, user.Tenant);
        return Ok(new
        {
            token,
            user = new { user.Id, user.FullName, user.Email, Role = user.Role.ToString(), user.TenantId },
            tenant = user.Tenant is null ? null : new
            {
                user.Tenant.Id,
                user.Tenant.Name,
                user.Tenant.Slug,
                BusinessType = user.Tenant.BusinessType.ToString(),
                user.Tenant.EvolutionInstanceName,
                user.Tenant.PrimaryColor,
                user.Tenant.BackgroundColor,
                user.Tenant.SurfaceColor,
                user.Tenant.AccentColor,
                user.Tenant.LogoUrl
            }
        });
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId)) return Unauthorized();

        var user = await _db.Users.Include(u => u.Tenant).FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return Unauthorized();

        return Ok(new
        {
            user = new { user.Id, user.FullName, user.Email, Role = user.Role.ToString(), user.TenantId },
            tenant = user.Tenant is null ? null : new
            {
                user.Tenant.Id,
                user.Tenant.Name,
                user.Tenant.Slug,
                BusinessType = user.Tenant.BusinessType.ToString(),
                user.Tenant.Phone,
                user.Tenant.OwnerWhatsAppJid,
                user.Tenant.Address,
                user.Tenant.TimeZoneId,
                user.Tenant.EvolutionInstanceName,
                user.Tenant.PrimaryColor,
                user.Tenant.BackgroundColor,
                user.Tenant.SurfaceColor,
                user.Tenant.AccentColor,
                user.Tenant.LogoUrl
            }
        });
    }
}
