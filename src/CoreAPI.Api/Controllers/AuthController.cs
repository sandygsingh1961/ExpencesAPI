using CoreAPI.Api.Http;
using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CoreAPI.Api.Controllers;

[AllowAnonymous, EnableRateLimiting("auth"), Route("api/auth")]
public sealed class AuthController(IAuthService auth, SessionCookie cookie) : ApiControllerBase
{
    [HttpPost("otp")]
    public async Task<IActionResult> SendOtp(OtpRequest request, CancellationToken ct) => Respond(await auth.SendOtpAsync(request, ct));

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct) => SignedIn(await auth.LoginAsync(request, ct));

    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct) => SignedIn(await auth.RegisterAsync(request, ct));

    [HttpPost("logout")]
    public IActionResult Logout() { cookie.Clear(HttpContext); return NoContent(); }

    // The token goes only into the cookie; the body carries just the user.
    private IActionResult SignedIn(Result<AuthResult> result) => Respond(result, r =>
    {
        cookie.Set(HttpContext, r.Token);
        return Ok(new AuthResponse(r.User));
    });
}
