using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Options;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace CoreAPI.Infrastructure.Services;

/// <summary>Emails the code through any SMTP server (Gmail, Brevo, your own). Configure the "Smtp" settings.</summary>
public sealed class SmtpOtpSender(IOptions<SmtpOptions> options, IOptions<OtpOptions> otpOptions) : IOtpSender
{
    private readonly SmtpOptions _o = options.Value;

    public async Task SendOtpAsync(string email, string otp, CancellationToken ct = default)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_o.FromName, _o.From));
        message.To.Add(MailboxAddress.Parse(email));   // the address was validated when the OTP was requested
        message.Subject = $"{otp} is your {_o.FromName} verification code";
        message.Body = new TextPart("plain")
        {
            Text = $"Your {_o.FromName} verification code is {otp}.\n\n" +
                   $"It expires in {otpOptions.Value.ExpiryMinutes} minutes and can be used once. " +
                   "Never share it with anyone.\n\nIf you did not ask for this code, you can ignore this email.",
        };

        using var client = new SmtpClient();
        await client.ConnectAsync(_o.Host, _o.Port, _o.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto, ct);
        if (!string.IsNullOrEmpty(_o.Username)) await client.AuthenticateAsync(_o.Username, _o.Password, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}

/// <summary>Used while no SMTP host is configured. Prints the code in the log ONLY in Development; elsewhere it refuses,
/// so a production server can never run without real delivery.</summary>
public sealed class ConsoleOtpSender(IHostEnvironment env, ILogger<ConsoleOtpSender> log) : IOtpSender
{
    public Task SendOtpAsync(string email, string otp, CancellationToken ct = default)
    {
        if (!env.IsDevelopment()) throw new InvalidOperationException("No SMTP server configured. Set the Smtp settings.");
        log.LogWarning("DEV ONLY - OTP for {Email}: {Otp}", Mask.Email(email), otp);
        return Task.CompletedTask;
    }
}
