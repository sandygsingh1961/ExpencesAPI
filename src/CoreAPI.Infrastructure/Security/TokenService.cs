using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Options;
using CoreAPI.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CoreAPI.Infrastructure.Security;

public static class ClaimNames { public const string UserId = "uid"; }

public sealed class TokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private readonly JwtOptions _o = options.Value;
    private readonly SigningCredentials _credentials = new(
        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Value.Key)), SecurityAlgorithms.HmacSha256);
    private readonly JwtSecurityTokenHandler _handler = new();

    public AccessToken Create(User user)
    {
        var now = clock.UtcNow();
        var expires = now.AddHours(_o.SessionHours);
        var token = new JwtSecurityToken(_o.Issuer, _o.Audience,
            [new Claim(ClaimNames.UserId, user.Id.ToString()), new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())],
            notBefore: now, expires: expires, signingCredentials: _credentials);
        return new AccessToken(_handler.WriteToken(token), new DateTimeOffset(expires, TimeSpan.Zero));
    }
}

public sealed class SecretHasher(IOptions<JwtOptions> options) : ISecretHasher
{
    // A separate key derived from the JWT key (domain separation), so the two uses never share raw key material.
    private readonly byte[] _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.Key), "otp-v1"u8);

    public byte[] Hash(string value) => HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(value));
    public bool Verify(string value, byte[] hash) => CryptographicOperations.FixedTimeEquals(Hash(value), hash);
}
