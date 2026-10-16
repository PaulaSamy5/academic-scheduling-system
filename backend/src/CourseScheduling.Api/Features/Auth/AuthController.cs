using System.Security.Claims;
using CourseScheduling.Api.Common;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Auth;

/// <summary>
/// Signing in and out. There is no registration: accounts are created by an admin (<see cref="UsersController"/>). Everything
/// except <c>login</c> needs a signed-in user.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(SchedulingDbContext db, IPasswordHasher<AppUser> hasher) : ControllerBase
{
    // Checked when the e-mail is unknown, so a wrong e-mail takes as long as a wrong password and says nothing about who has an account.
    private static readonly AppUser Dummy = new() { Email = "x@x.x", DisplayName = "x", PasswordHash = "-", SecurityStamp = "-" };
    private static readonly string DummyHash = new PasswordHasher<AppUser>().HashPassword(Dummy, "not-a-real-password");

    [AllowAnonymous]
    [EnableRateLimiting(AuthSetup.LoginRateLimit)]
    [HttpPost("login")]
    public async Task<UserDto> Login(LoginRequest request, CancellationToken ct)
    {
        var email = AuthSetup.NormalizeEmail(request.Email);
        var user = email is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        var verified = hasher.VerifyHashedPassword(user ?? Dummy, user?.PasswordHash ?? DummyHash, request.Password ?? string.Empty);
        if (user is null || verified == PasswordVerificationResult.Failed)
        {
            throw new BusinessRuleException("Incorrect e-mail or password.", StatusCodes.Status401Unauthorized);
        }

        // Only someone who knows the password is told the account is switched off.
        if (!user.IsActive)
        {
            throw new BusinessRuleException("This account is disabled. Ask an administrator to enable it.", StatusCodes.Status403Forbidden);
        }

        if (verified == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, request.Password!);
        }

        user.LastLoginAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthSetup.CreatePrincipal(user),
            new AuthenticationProperties { IsPersistent = true });
        return UserDto.From(user);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    /// <summary>Who is signed in. A 401 means nobody is, which is how the app knows to show the sign-in page.</summary>
    [HttpGet("me")]
    public async Task<UserDto> Me(CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == CurrentUserId(), ct);
        return UserDto.From(user);
    }

    /// <summary>Changing your own password signs out every other session that account has.</summary>
    [HttpPost("change-password")]
    public async Task<UserDto> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == CurrentUserId(), ct);
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            throw new BusinessRuleException("The current password is not correct.");
        }

        if (AuthSetup.PasswordProblem(request.NewPassword) is { } problem)
        {
            throw new BusinessRuleException(problem);
        }

        user.PasswordHash = hasher.HashPassword(user, request.NewPassword!);
        user.SecurityStamp = AuthSetup.NewStamp();
        await db.SaveChangesAsync(ct);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthSetup.CreatePrincipal(user),
            new AuthenticationProperties { IsPersistent = true });
        return UserDto.From(user);
    }

    private int CurrentUserId() => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

public sealed record LoginRequest(string? Email, string? Password);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public sealed record UserDto(int Id, string Email, string DisplayName, bool IsActive, bool IsAdmin, DateTime CreatedAtUtc, DateTime? LastLoginAtUtc)
{
    public static UserDto From(AppUser u) => new(u.Id, u.Email, u.DisplayName, u.IsActive, u.IsAdmin, u.CreatedAtUtc, u.LastLoginAtUtc);
}
