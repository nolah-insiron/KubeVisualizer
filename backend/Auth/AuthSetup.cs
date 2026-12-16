using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

namespace KubeVisualizer.Api.Auth;

public static class AuthSetup
{
    private const string LoginRateLimit = "login";

    /// <summary>
    /// Cookie session for the single admin. Every endpoint requires it unless it opts
    /// out with <c>AllowAnonymous()</c> - new endpoints are protected by default.
    /// </summary>
    public static void AddAdminAuth(this IServiceCollection services)
    {
        services.AddSingleton<AdminToken>();

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "kubevisualizer.session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                // Secure whenever the request is HTTPS (behind an Ingress this relies on
                // forwarded headers, see k8s/overlays/homelab).
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromDays(7);
                options.SlidingExpiration = true;
                // This is an API for the SPA: answer with status codes, not redirects.
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });

        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<AdminToken>((options, token) =>
                options.TicketDataFormat = new TicketDataFormat(new FixedKeyDataProtector(token.CookieKey)));

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        // Brute-force brake on the login endpoint, per client address.
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static void MapAuthEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").AllowAnonymous();

        auth.MapGet("/status", (HttpContext context, AdminToken token) => Results.Ok(new
        {
            configured = token.IsConfigured,
            authenticated = context.User.Identity?.IsAuthenticated == true,
        }));

        auth.MapPost("/login", async (LoginRequest request, HttpContext context, AdminToken token) =>
        {
            if (!token.Matches(request.Token)) return Results.Unauthorized();

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "admin")],
                CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
            return Results.NoContent();
        }).RequireRateLimiting(LoginRateLimit);

        auth.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.NoContent();
        });
    }

    private record LoginRequest(string? Token);
}
