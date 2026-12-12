using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using VoidGuitar.Server.Data;

namespace VoidGuitar.Server.Services;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const string DefaultDevSigningKey = "VoidGuitar-Dev-Jwt-Signing-Key-Change-In-Prod-2026-Minimum-32Chars!";

    public string Issuer { get; set; } = "VoidGuitar.Server";
    public string Audience { get; set; } = "VoidGuitar.Client";
    public string SigningKey { get; set; } = string.Empty;
    public int ExpirationMinutes { get; set; } = 60 * 24 * 7;
}

public sealed class JwtTokenService
{
    public const string VERSION_CLAIM = "token_version";
    private readonly JwtOptions _options;

    public JwtTokenService(JwtOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public (string Token, DateTimeOffset ExpiresAtUtc) CreateToken(ServerUserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        var now = DateTimeOffset.UtcNow;
        var expires = now.AddMinutes(Math.Max(5, _options.ExpirationMinutes));
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new Claim[]
        {
            new(JwtRegisteredClaimNames.Sub, account.Id.ToString()),
            new(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, account.Email),
            new(JwtRegisteredClaimNames.Name, account.DisplayName),
            new(VERSION_CLAIM, account.TokenVersion.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };

        var jwt = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: credentials);

        var serialized = new JwtSecurityTokenHandler().WriteToken(jwt);
        return (serialized, expires);
    }
}
