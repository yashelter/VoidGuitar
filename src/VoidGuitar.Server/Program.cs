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

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey) || jwtOptions.SigningKey.Length < 32)
{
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
    if (usePostgres && !string.IsNullOrWhiteSpace(postgresConn))
    {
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

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VoidGuitarServerDbContext>();
    await db.Database.EnsureCreatedAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else if (!app.Environment.IsEnvironment("Testing"))
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok", provider = usePostgres ? "PostgreSQL" : "Sqlite" }));

app.MapPost("/api/auth/register", async (
    AuthRegisterRequest request,
    VoidGuitarServerDbContext db,
    IPasswordHasher<ServerUserAccount> passwordHasher,
    JwtTokenService tokenService,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) ||
        string.IsNullOrWhiteSpace(request.Password) ||
        request.Password.Length < 6)
    {
        return Results.BadRequest(new { error = "Valid email and password (>= 6 chars) are required." });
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
    await db.SaveChangesAsync(ct);

    var (token, expiresAt) = tokenService.CreateToken(account);
    return Results.Ok(new AuthResponse(account.Id, account.Email, account.DisplayName, token, expiresAt));
});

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
});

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

    var response = await syncService.PushAsync(userId, request, ct);
    return Results.Ok(response);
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

static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
{
    var claimValue = principal.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
    return Guid.TryParse(claimValue, out userId);
}

public partial class Program
{
}
