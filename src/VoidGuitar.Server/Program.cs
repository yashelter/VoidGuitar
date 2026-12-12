using System.ComponentModel.DataAnnotations;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Npgsql;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using VoidGuitar.Server.Data;
using VoidGuitar.Server.Services;
using VoidGuitar.Storage.Sync;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

JwtOptions jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
const int MIN_KEY_BYTES = 32;
const int MIN_PASSWORD_LENGTH = 10;
const int MAX_EMAIL_LENGTH = 254;
const int MAX_DISPLAY_LENGTH = 128;
const string AUTH_POLICY = "auth";
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey) ||
    Encoding.UTF8.GetByteCount(jwtOptions.SigningKey) < MIN_KEY_BYTES ||
    jwtOptions.SigningKey.Trim() == JwtOptions.DefaultDevSigningKey)
{
    if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
    {
        throw new InvalidOperationException("Set Jwt:SigningKey to a private key of at least 32 bytes.");
    }
    jwtOptions.SigningKey = JwtOptions.DefaultDevSigningKey;
}
builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<IPasswordHasher<ServerUserAccount>, PasswordHasher<ServerUserAccount>>();

var providerName = builder.Configuration["DatabaseProvider"];
var postgresConn = builder.Configuration.GetConnectionString("Postgres");
var usePostgres = string.Equals(providerName, "PostgreSQL", StringComparison.OrdinalIgnoreCase) ||
                 (!string.IsNullOrWhiteSpace(postgresConn) &&
                  !string.Equals(providerName, "Sqlite", StringComparison.OrdinalIgnoreCase));

builder.Services.AddDbContext<VoidGuitarServerDbContext>(options =>
{
    if (usePostgres)
    {
        if (string.IsNullOrWhiteSpace(postgresConn))
        {
            throw new InvalidOperationException("Set ConnectionStrings:Postgres for the PostgreSQL provider.");
        }
        options.UseNpgsql(postgresConn);
    }
    else
    {
        var sqliteConn = builder.Configuration.GetConnectionString("Sqlite") ?? "Data Source=voidguitar_server.db";
        options.UseSqlite(sqliteConn);
    }
});

builder.Services.AddScoped<SyncServerService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                if (context.Principal is not ClaimsPrincipal principal || !TryGetUserId(principal, out Guid id) ||
                    !Guid.TryParse(principal.FindFirstValue(JwtTokenService.VERSION_CLAIM), out Guid version))
                {
                    context.Fail("Invalid account claims.");
                    return;
                }

                VoidGuitarServerDbContext db = context.HttpContext.RequestServices.GetRequiredService<VoidGuitarServerDbContext>();
                if (!await db.Accounts.AnyAsync(a => a.Id == id && a.TokenVersion == version, context.HttpContext.RequestAborted))
                {
                    context.Fail("Token revoked.");
                }
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AUTH_POLICY, context =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VoidGuitarServerDbContext>();
    await db.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else if (!app.Environment.IsEnvironment("Testing"))
{
    app.UseHttpsRedirection();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (VoidGuitarServerDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));

app.MapPost("/api/auth/register", async (
    AuthRegisterRequest request,
    VoidGuitarServerDbContext db,
    IPasswordHasher<ServerUserAccount> passwordHasher,
    JwtTokenService tokenService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) ||
        string.IsNullOrWhiteSpace(request.Password) ||
        request.Password.Length < MIN_PASSWORD_LENGTH ||
        request.Email.Length > MAX_EMAIL_LENGTH ||
        request.DisplayName?.Length > MAX_DISPLAY_LENGTH ||
        !new EmailAddressAttribute().IsValid(request.Email.Trim()))
    {
        return Results.BadRequest(new { error = "Valid email and password (>= 10 chars) are required." });
    }

    var trimmedEmail = request.Email.Trim();
    var normalized = trimmedEmail.ToUpperInvariant();

    var exists = await db.Accounts.AsNoTracking().AnyAsync(a => a.NormalizedEmail == normalized, ct);
    if (exists)
    {
        return Results.Conflict(new { error = "An account with this email already exists." });
    }

    var account = new ServerUserAccount
    {
        Id = Guid.NewGuid(),
        Email = trimmedEmail,
        NormalizedEmail = normalized,
        DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? trimmedEmail : request.DisplayName.Trim(),
        CreatedAtUtc = DateTimeOffset.UtcNow
    };
    account.PasswordHash = passwordHasher.HashPassword(account, request.Password);

    db.Accounts.Add(account);
    try
    {
        await db.SaveChangesAsync(ct);
    }
    catch (DbUpdateException ex) when (IsUniqueConflict(ex))
    {
        return Results.Conflict();
    }

    var (token, expiresAt) = tokenService.CreateToken(account);
    return Results.Ok(new AuthResponse(account.Id, account.Email, account.DisplayName, token, expiresAt));
}).RequireRateLimiting(AUTH_POLICY);

app.MapPost("/api/auth/login", async (
    AuthLoginRequest request,
    VoidGuitarServerDbContext db,
    IPasswordHasher<ServerUserAccount> passwordHasher,
    JwtTokenService tokenService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
    {
        return Results.Unauthorized();
    }

    var normalized = request.Email.Trim().ToUpperInvariant();
    var account = await db.Accounts.FirstOrDefaultAsync(a => a.NormalizedEmail == normalized, ct);
    if (account is null)
    {
        return Results.Unauthorized();
    }

    var result = passwordHasher.VerifyHashedPassword(account, account.PasswordHash, request.Password);
    if (result == PasswordVerificationResult.Failed)
    {
        return Results.Unauthorized();
    }

    var (token, expiresAt) = tokenService.CreateToken(account);
    return Results.Ok(new AuthResponse(account.Id, account.Email, account.DisplayName, token, expiresAt));
}).RequireRateLimiting(AUTH_POLICY);

app.MapPost("/api/auth/refresh", async (ClaimsPrincipal user, VoidGuitarServerDbContext db, JwtTokenService tokens, CancellationToken ct) =>
{
    if (!TryGetUserId(user, out Guid id) ||
        !Guid.TryParse(user.FindFirstValue(JwtTokenService.VERSION_CLAIM), out Guid version) ||
        await db.Accounts.SingleOrDefaultAsync(a => a.Id == id && a.TokenVersion == version, ct) is not ServerUserAccount account)
    {
        return Results.Unauthorized();
    }
    (string token, DateTimeOffset expiresAt) = tokens.CreateToken(account);
    return Results.Ok(new AuthResponse(id, account.Email, account.DisplayName, token, expiresAt));
}).RequireAuthorization();

app.MapPost("/api/auth/revoke", async (ClaimsPrincipal user, VoidGuitarServerDbContext db, CancellationToken ct) =>
{
    if (!TryGetUserId(user, out Guid id))
    {
        return Results.Unauthorized();
    }
    Guid version = Guid.NewGuid();
    await db.Accounts.Where(a => a.Id == id).ExecuteUpdateAsync(set => set.SetProperty(a => a.TokenVersion, version), ct);
    return Results.NoContent();
}).RequireAuthorization();

app.MapDelete("/api/account", async (ClaimsPrincipal user, SyncServerService sync, CancellationToken ct) =>
{
    if (!TryGetUserId(user, out Guid id))
    {
        return Results.Unauthorized();
    }
    await sync.DeleteAccountAsync(id, ct);
    return Results.NoContent();
}).RequireAuthorization();

app.MapPost("/api/sync/push", async (
    SyncPushRequest request,
    ClaimsPrincipal user,
    SyncServerService syncService,
    CancellationToken ct) =>
{
    if (!TryGetUserId(user, out var userId))
    {
        return Results.Unauthorized();
    }

    if (!request.IsWithinLimits())
    {
        return Results.BadRequest();
    }

    try
    {
        return Results.Ok(await syncService.PushAsync(userId, request, ct));
    }
    catch (DbUpdateException ex) when (IsUniqueConflict(ex))
    {
        return Results.Conflict();
    }
    catch (InvalidDataException)
    {
        return Results.BadRequest();
    }
}).RequireAuthorization();

app.MapGet("/api/sync/pull", async (
    long? since,
    ClaimsPrincipal user,
    SyncServerService syncService,
    CancellationToken ct) =>
{
    if (!TryGetUserId(user, out var userId))
    {
        return Results.Unauthorized();
    }

    var response = await syncService.PullAsync(userId, since ?? 0L, ct);
    return Results.Ok(response);
}).RequireAuthorization();

app.Run();

static bool IsUniqueConflict(DbUpdateException exception) =>
    exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
        or SqliteException { SqliteExtendedErrorCode: 2067 or 1555 };

static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
{
    var claimValue = principal.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
    return Guid.TryParse(claimValue, out userId);
}

public partial class Program
{
}
