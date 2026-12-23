using System.Threading.Channels;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Infrastructure.Services;

/// <summary>Queues the email and returns at once, so "Send OTP" answers in milliseconds instead of waiting for SMTP
/// (connect, TLS, login, send = several seconds). A background worker sends the queued emails. If delivery fails it is
/// logged, and the user can ask for a new code after the resend pause.</summary>
public sealed class BackgroundOtpSender(SmtpOtpSender inner, ILogger<BackgroundOtpSender> log) : BackgroundService, IOtpSender
{
    private readonly Channel<(string Email, string Otp)> _queue =
        Channel.CreateBounded<(string, string)>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.Wait });

    public async Task SendOtpAsync(string email, string otp, CancellationToken ct = default) =>
        await _queue.Writer.WriteAsync((email, otp), ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (email, otp) in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            for (var attempt = 1; attempt <= 2; attempt++)   // one retry for a transient SMTP error
            {
                try { await inner.SendOtpAsync(email, otp, stoppingToken); break; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "OTP email to {Email} failed (attempt {Attempt})", Mask.Email(email), attempt);
                }
            }
        }
    }
}
