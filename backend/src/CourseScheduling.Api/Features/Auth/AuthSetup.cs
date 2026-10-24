using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Auth;

/// <summary>Settings under <c>Auth</c>. The bootstrap admin is only used to create the first account when there are no users at all.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>How long a session lasts without use. Using the app renews it.</summary>
    public int SessionDays { get; set; } = 14;

    /// <summary>Sign-in attempts allowed per address every five minutes (slows password guessing).</summary>
    public int LoginAttemptsPerFiveMinutes { get; set; } = 10;

    public string? BootstrapAdminEmail { get; set; }
    public string? BootstrapAdminPassword { get; set; }
    public string BootstrapAdminName { get; set; } = "Administrator";
}

public static class AuthSetup
{
    public const string AdminPolicy = "Admin";
    public const string LoginRateLimit = "login";
    public const string AdminClaim = "is_admin";
    public const string StampClaim = "stamp";

    public const int MinPasswordLength = 10;
    public const int MaxPasswordLength = 128;

    /// <summary>
    /// Cookie sessions (HttpOnly, SameSite=Lax, Secure whenever the site is served over HTTPS) and a rule that every endpoint needs a
    /// signed-in user unless it says otherwise. The user is re-read on each request, so disabling an account or resetting its
    /// password ends its sessions immediately.
    /// </summary>
    public static void AddSchedulingAuth(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        services.Configure<AuthOptions>(config.GetSection(AuthOptions.SectionName));
        services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
        var configured = config.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        var days = configured.SessionDays;

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "schedule.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromDays(days);
            o.SlidingExpiration = true;

            // An API: answer 401 / 403 instead of redirecting to a login page.
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = async ctx =>
            {
                var idText = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var stamp = ctx.Principal?.FindFirstValue(StampClaim);
                if (!int.TryParse(idText, out var id) || stamp is null)
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                var db = ctx.HttpContext.RequestServices.GetRequiredService<SchedulingDbContext>();
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
                if (user is null || !user.IsActive || user.SecurityStamp != stamp)
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                // Rights always come from the database, so making someone an admin (or not) takes effect at once.
                ctx.ReplacePrincipal(CreatePrincipal(user));
            };
        });

        services.AddAuthorization(o =>
        {
            o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            o.AddPolicy(AdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim(AdminClaim, "true"));
        });

        // Slows down password guessing: a handful of sign-in attempts per address every few minutes.
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(LoginRateLimit, http => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = configured.LoginAttemptsPerFiveMinutes, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
            o.OnRejected = async (ctx, ct) =>
            {
                ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await ctx.HttpContext.Response.WriteAsJsonAsync(new { title = "Too many sign-in attempts. Wait a few minutes and try again.", status = 429 }, ct);
            };
        });
    }

    public static ClaimsPrincipal CreatePrincipal(AppUser user)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Name, user.DisplayName),
                new Claim(AdminClaim, user.IsAdmin ? "true" : "false"),
                new Claim(StampClaim, user.SecurityStamp),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    public static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>A readable random password (no look-alike characters), used only by the Development-only admin-seeding
    /// endpoint (see Program.cs). Never logged or written to configuration — the caller sees it once, in that endpoint's
    /// response body, the same way a freshly-created or reset account's password is shown once in the UI.</summary>
    public static string GenerateDevPassword()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(20);
        return string.Create(bytes.Length, bytes, static (span, state) =>
        {
            for (var i = 0; i < state.Length; i++)
            {
                span[i] = alphabet[state[i] % alphabet.Length];
            }
        });
    }

    /// <summary>Lower-cased, trimmed e-mail, or null when it is not a plausible address.</summary>
    public static string? NormalizeEmail(string? email)
    {
        var e = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(e) || e.Length > 254 || !MailAddress.TryCreate(e, out var parsed) || parsed.Address != e || !e.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        return e;
    }

    public static string? PasswordProblem(string? password) => password switch
    {
        null or "" => "Enter a password.",
        { Length: < MinPasswordLength } => $"The password must be at least {MinPasswordLength} characters.",
        { Length: > MaxPasswordLength } => $"The password can be at most {MaxPasswordLength} characters.",
        _ => null,
    };

    /// <summary>Creates the first admin from configuration, only when there are no accounts at all. Never overwrites anything.</summary>
    public static async Task BootstrapAdminAsync(IServiceProvider services, ILogger logger)
    {
        var options = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value;
        var db = services.GetRequiredService<SchedulingDbContext>();
        if (await db.Users.AnyAsync())
        {
            return;
        }

        var email = NormalizeEmail(options.BootstrapAdminEmail);
        if (email is null || PasswordProblem(options.BootstrapAdminPassword) is not null)
        {
            logger.LogWarning("There are no user accounts and no valid Auth:BootstrapAdminEmail / Auth:BootstrapAdminPassword is set, so nobody can sign in yet.");
            return;
        }

        var user = new AppUser { Email = email, DisplayName = options.BootstrapAdminName, PasswordHash = "-", IsAdmin = true, SecurityStamp = NewStamp() };
        user.PasswordHash = services.GetRequiredService<IPasswordHasher<AppUser>>().HashPassword(user, options.BootstrapAdminPassword!);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        logger.LogInformation("Created the first administrator account {Email}.", email);
    }
}
