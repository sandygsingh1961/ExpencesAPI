using System.ComponentModel.DataAnnotations;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;

namespace CoreAPI.Application.Features.Auth;

public sealed record OtpRequest(
    [Required, RegularExpression(Patterns.Mobile, ErrorMessage = "Enter a valid 10-digit mobile number.")] string Mobile,
    [Required, RegularExpression("^(login|register)$")] string Purpose,
    [StringLength(254)] string? Email = null);   // required when registering; login uses the address saved on the account

public sealed record LoginRequest(
    [Required, RegularExpression(Patterns.Mobile, ErrorMessage = "Enter a valid 10-digit mobile number.")] string Mobile,
    [Required, RegularExpression(Patterns.Otp, ErrorMessage = "OTP must be 6 digits.")] string Otp);

public sealed record RegisterRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, RegularExpression(Patterns.Mobile, ErrorMessage = "Enter a valid 10-digit mobile number.")] string Mobile,
    [Required, StringLength(254)] string Email,
    [Required, RegularExpression(Patterns.Otp, ErrorMessage = "OTP must be 6 digits.")] string Otp);

public sealed record UserDto(string Name, string Mobile, string Email, DateTime JoinedAt);
/// <summary>Reply to "send OTP": where the code went, with the address partly hidden.</summary>
public sealed record OtpSentResponse(string SentTo);
/// <summary>The login/register response body. The token itself travels only in the HttpOnly cookie.</summary>
public sealed record AuthResponse(UserDto User);
/// <summary>What the service returns; the API layer sets the cookie from <see cref="Token"/>.</summary>
public sealed record AuthResult(UserDto User, AccessToken Token);
