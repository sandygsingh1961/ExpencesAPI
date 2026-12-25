using System.ComponentModel.DataAnnotations;

namespace CoreAPI.Application.Options;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    [Required, MinLength(32)] public string Key { get; set; } = "";   // 32+ random chars: user-secrets / env Jwt__Key / vault
    [Required] public string Issuer { get; set; } = "";
    [Required] public string Audience { get; set; } = "";
    [Range(1, 72)] public int SessionHours { get; set; } = 8;
}

public sealed class OtpOptions
{
    public const string Section = "Otp";
    [Range(1, 30)] public int ExpiryMinutes { get; set; } = 5;
    [Range(1, 10)] public int MaxAttempts { get; set; } = 5;
    [Range(0, 600)] public int ResendSeconds { get; set; } = 30;   // minimum gap between two OTPs for one number or email
    [Range(1, 50)] public int MaxPerHour { get; set; } = 5;        // OTP emails one address can receive per hour (stops mail bombing)
}

/// <summary>Outgoing mail server. Host, port and From are settings; Username and Password belong in user-secrets / env vars.</summary>
public sealed class SmtpOptions
{
    public const string Section = "Smtp";
    public string Host { get; set; } = "";
    [Range(1, 65535)] public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    public string FromName { get; set; } = "Expences";
    public bool UseStartTls { get; set; } = true;
}

/// <summary>S3 bucket for uploaded images. Credentials come from the AWS default chain (env vars, profile, IAM role), never from this file.</summary>
public sealed class S3Options
{
    public const string Section = "S3";
    public string BucketName { get; set; } = "";
    public string Region { get; set; } = "ap-south-1";
    public string KeyPrefix { get; set; } = "uploads";
    public string? ServiceUrl { get; set; }                 // only for S3-compatible servers such as MinIO / LocalStack
    [Range(1, 60)] public int UrlExpiryMinutes { get; set; } = 15;
}
