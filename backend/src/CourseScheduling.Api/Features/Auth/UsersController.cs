using System.Security.Claims;
using CourseScheduling.Api.Common;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Auth;

/// <summary>
/// Managing accounts: only an admin can create users, switch them on or off, or reset a password. There is no self-registration.
/// Accounts are never deleted (disabling keeps the record), and the last active admin can never be removed or disabled.
/// </summary>
[ApiController]
[Authorize(Policy = AuthSetup.AdminPolicy)]
[Route("api/users")]
public sealed class UsersController(SchedulingDbContext db, IPasswordHasher<AppUser> hasher) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<UserDto>> List(CancellationToken ct) =>
        (await db.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync(ct)).Select(UserDto.From).ToList();

    [HttpPost]
    public async Task<UserDto> Create(CreateUserRequest request, CancellationToken ct)
    {
        var email = AuthSetup.NormalizeEmail(request.Email) ?? throw new BusinessRuleException("Enter a valid e-mail address.");
        var name = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
        {
            throw new BusinessRuleException("Enter the person's name.");
        }

        if (AuthSetup.PasswordProblem(request.Password) is { } problem)
        {
            throw new BusinessRuleException(problem);
        }

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            throw BusinessRuleException.Conflict("An account with this e-mail already exists.");
        }

        var user = new AppUser { Email = email, DisplayName = name, PasswordHash = "-", IsAdmin = request.IsAdmin == true, SecurityStamp = AuthSetup.NewStamp() };
        user.PasswordHash = hasher.HashPassword(user, request.Password!);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return UserDto.From(user);
    }

    [HttpPut("{id:int}")]
    public async Task<UserDto> Update(int id, UpdateUserRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw BusinessRuleException.NotFound("User");
        var name = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
        {
            throw new BusinessRuleException("Enter the person's name.");
        }

        var wantActive = request.IsActive ?? user.IsActive;
        var wantAdmin = request.IsAdmin ?? user.IsAdmin;
        var isMe = id == int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (isMe && (!wantActive || !wantAdmin))
        {
            throw new BusinessRuleException("You cannot disable your own account or remove your own admin rights. Ask another admin.");
        }

        if ((user.IsActive && user.IsAdmin) && (!wantActive || !wantAdmin) && !await db.Users.AnyAsync(u => u.Id != id && u.IsActive && u.IsAdmin, ct))
        {
            throw new BusinessRuleException("There must always be at least one active admin.");
        }

        user.DisplayName = name;
        if (user.IsActive && !wantActive)
        {
            user.SecurityStamp = AuthSetup.NewStamp();   // ends the sessions they have right now
        }

        user.IsActive = wantActive;
        user.IsAdmin = wantAdmin;
        await db.SaveChangesAsync(ct);
        return UserDto.From(user);
    }

    /// <summary>Sets a new password for someone (for example when they forgot theirs). Their current sessions end.</summary>
    [HttpPost("{id:int}/password")]
    public async Task<UserDto> ResetPassword(int id, ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw BusinessRuleException.NotFound("User");
        if (AuthSetup.PasswordProblem(request.Password) is { } problem)
        {
            throw new BusinessRuleException(problem);
        }

        user.PasswordHash = hasher.HashPassword(user, request.Password!);
        user.SecurityStamp = AuthSetup.NewStamp();
        await db.SaveChangesAsync(ct);
        return UserDto.From(user);
    }
}

public sealed record CreateUserRequest(string? Email, string? DisplayName, string? Password, bool? IsAdmin);

public sealed record UpdateUserRequest(string? DisplayName, bool? IsActive, bool? IsAdmin);

public sealed record ResetPasswordRequest(string? Password);
