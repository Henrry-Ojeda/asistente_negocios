using System.Text;
using System.Threading.RateLimiting;
using AsistenteNegocios.Api.Hubs;
using AsistenteNegocios.Api.Middleware;
using AsistenteNegocios.Api.Services;
using AsistenteNegocios.Core.Interfaces;
using AsistenteNegocios.Infrastructure.Persistence;
using AsistenteNegocios.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Server=(localdb)\\mssqllocaldb;Database=AsistenteNegociosDb;Trusted_Connection=True;TrustServerCertificate=True;";

builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddDbContext<AppDbContext>(opt => opt.UseSqlServer(connStr));

builder.Services.AddSingleton(new SecretProtector(
    builder.Configuration["Security:EncryptionKey"]
    ?? builder.Configuration["Jwt:Key"]
    ?? "AsistenteNegocios_SuperSecret_DevKey_2026_ChangeInProduction!"));
builder.Services.AddScoped<TenantProvisioningService>();
builder.Services.AddScoped<AvailabilityService>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddRateLimiter(opt =>
{
    opt.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    opt.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    opt.AddPolicy("webhook", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 5 }));
});
builder.Services.AddHttpClient<EvolutionApiClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient<GeminiAssistantService>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHostedService<ReminderBackgroundService>();

var jwtKey = builder.Configuration["Jwt:Key"] ?? "AsistenteNegocios_SuperSecret_DevKey_2026_ChangeInProduction!";
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opt =>
    {
        opt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "AsistenteNegocios",
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "AsistenteNegociosClients",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };
        // Permitir token JWT por query string para SignalR
        opt.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var accessToken = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    ctx.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddSignalR();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Asistente Negocios SaaS API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header usando Bearer. Ej: 'Bearer {token}'",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

var allowedCorsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(opt =>
{
    opt.AddDefaultPolicy(p =>
    {
        p.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
        if (builder.Environment.IsDevelopment())
        {
            p.SetIsOriginAllowed(_ => true);
        }
        else
        {
            p.SetIsOriginAllowed(origin =>
                allowedCorsOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) ||
                (Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
                 (uri.Host.EndsWith(".vercel.app", StringComparison.OrdinalIgnoreCase) ||
                  uri.Host.Equals("queseracampoverde.duckdns.org", StringComparison.OrdinalIgnoreCase))));
        }
    });
});

var app = builder.Build();

// Inicialización automática de esquema y SuperAdmin (evitar bloquear si es entorno de test sin SQL Server)
if (!app.Environment.IsEnvironment("Testing"))
{
    try
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tCtx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        await db.Database.EnsureCreatedAsync();
        await DatabaseSeeder.SeedAsync(
            db,
            tCtx,
            builder.Configuration["SuperAdmin:Email"] ?? "admin@asistentenegocios.com",
            builder.Configuration["SuperAdmin:Password"] ?? "Admin2026!");
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "No se pudo inicializar SQL Server al arrancar (revisa ConnectionStrings:DefaultConnection).");
    }
}

app.UseSwagger();
app.UseSwaggerUI();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    ctx.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    ctx.Response.Headers["X-XSS-Protection"] = "0";
    await next();
});
app.UseCors();
app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();

var uploadsPath = Path.Combine(Directory.GetCurrentDirectory(), "uploads");
Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadsPath),
    RequestPath = "/uploads"
});

app.UseAuthentication();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "AsistenteNegocios.Api", utc = DateTime.UtcNow }));
app.MapControllers();
app.MapHub<InboxHub>("/hubs/inbox");
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }
