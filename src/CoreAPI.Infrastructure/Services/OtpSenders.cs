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
using System.Net;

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
        var minutes = otpOptions.Value.ExpiryMinutes;
        message.Body = new BodyBuilder
        {
            // Plain text for clients that cannot show HTML, HTML for everyone else.
            TextBody = $"Your {_o.FromName} verification code is {otp}.\n\n" +
                       $"It expires in {minutes} minutes and can be used once. Never share it with anyone.\n\n" +
                       "If you did not ask for this code, you can ignore this email.",
            HtmlBody = OtpEmailTemplate.Html(WebUtility.HtmlEncode(_o.FromName), otp, minutes),
        }.ToMessageBody();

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

/// <summary>The HTML of the verification email. Built the way email apps need it: nested tables, inline styles, solid
/// background colours (gradients, shadows and rounded corners are only a bonus where supported) and no CSS classes.</summary>
internal static class OtpEmailTemplate
{
    public static string Html(string appName, string otp, int minutes)
    {
        // One box per digit: looks good everywhere and cannot wrap or lose its spacing.
        var digits = string.Concat(otp.Select(d =>
            $"<td width=\"46\" height=\"58\" align=\"center\" valign=\"middle\" bgcolor=\"#eef2ff\" " +
            $"style=\"width:46px;height:58px;background-color:#eef2ff;border:2px solid #c7d2fe;border-radius:10px;" +
            $"font-family:'Courier New',Courier,monospace;font-size:30px;font-weight:bold;color:#3730a3;\">{d}</td>" +
            "<td width=\"6\" style=\"width:6px;font-size:0;line-height:0;\">&nbsp;</td>"));
        var year = DateTime.UtcNow.Year;
        var font = "font-family:'Segoe UI',Roboto,Helvetica,Arial,sans-serif;";

        return $$"""
<!DOCTYPE html>
<html lang="en" xmlns="http://www.w3.org/1999/xhtml">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="x-apple-disable-message-reformatting">
<meta name="color-scheme" content="light only">
<meta name="supported-color-schemes" content="light only">
<title>{{appName}} verification code</title>
</head>
<body style="margin:0;padding:0;background-color:#eef0f8;{{font}}">
<div style="display:none;font-size:1px;line-height:1px;max-height:0;max-width:0;opacity:0;overflow:hidden;">Your {{appName}} verification code is {{otp}}. It expires in {{minutes}} minutes.</div>

<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#eef0f8" style="background-color:#eef0f8;">
<tr><td align="center" style="padding:28px 12px;">

  <table role="presentation" width="520" cellpadding="0" cellspacing="0" border="0" bgcolor="#ffffff" style="width:100%;max-width:520px;background-color:#ffffff;border-radius:18px;border:1px solid #e0e3f2;">

    <!-- header -->
    <tr><td align="center" bgcolor="#4f46e5" style="background-color:#4f46e5;background-image:linear-gradient(135deg,#4f46e5,#7c3aed);border-radius:18px 18px 0 0;padding:34px 24px 30px;">
      <table role="presentation" cellpadding="0" cellspacing="0" border="0" align="center"><tr>
        <td width="64" height="64" align="center" valign="middle" bgcolor="#6d66ee" style="width:64px;height:64px;background-color:#6d66ee;border-radius:32px;font-size:30px;line-height:64px;">&#128274;</td>
      </tr></table>
      <div style="{{font}}font-size:26px;font-weight:bold;color:#ffffff;padding-top:14px;">{{appName}}</div>
      <div style="{{font}}font-size:14px;color:#dfe3ff;padding-top:4px;">Secure sign-in verification</div>
    </td></tr>

    <!-- message -->
    <tr><td style="padding:30px 32px 6px;{{font}}">
      <div style="font-size:20px;font-weight:bold;color:#1f2430;padding-bottom:8px;">Verify it&rsquo;s you</div>
      <div style="font-size:15px;line-height:24px;color:#4b5563;">Enter this one-time code on the {{appName}} screen to finish signing in.</div>
    </td></tr>

    <!-- code -->
    <tr><td align="center" style="padding:22px 20px 8px;">
      <table role="presentation" cellpadding="0" cellspacing="0" border="0" align="center"><tr>{{digits}}</tr></table>
    </td></tr>
    <tr><td align="center" style="padding:10px 24px 24px;{{font}}font-size:14px;color:#6b7280;">
      Valid for <b style="color:#1f2430;">{{minutes}} minutes</b> &nbsp;&bull;&nbsp; use it once
    </td></tr>

    <!-- warning -->
    <tr><td style="padding:0 32px 30px;">
      <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr>
        <td width="4" bgcolor="#f59e0b" style="width:4px;background-color:#f59e0b;font-size:0;line-height:0;">&nbsp;</td>
        <td bgcolor="#fff7e6" style="background-color:#fff7e6;padding:12px 14px;{{font}}font-size:13px;line-height:20px;color:#92400e;">
          <b>Never share this code with anyone.</b> {{appName}} will never call, message or email you to ask for it.
        </td>
      </tr></table>
    </td></tr>

    <!-- footer -->
    <tr><td align="center" bgcolor="#f7f8fd" style="background-color:#f7f8fd;border-top:1px solid #e5e7f3;border-radius:0 0 18px 18px;padding:20px 24px;{{font}}font-size:12px;line-height:19px;color:#8b92a5;">
      Didn&rsquo;t ask for this? You can safely ignore this email &mdash; nobody can sign in without the code.<br>
      &copy; {{year}} {{appName}}
    </td></tr>

  </table>

</td></tr></table>
</body>
</html>
""";
    }
}
