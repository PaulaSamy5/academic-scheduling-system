namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A person who can sign in to the application. Accounts are created only by an admin (there is no self-registration). Every
/// signed-in user can manage the schedule; <see cref="IsAdmin"/> only adds managing accounts. The password is never stored,
/// only its salted hash. A disabled user cannot sign in and any session they have stops working at once.
/// </summary>
public class AppUser
{
    public int Id { get; set; }

    /// <summary>The sign-in name. Stored lower-cased so the unique index is case-insensitive in practice.</summary>
    public required string Email { get; set; }

    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsAdmin { get; set; }

    /// <summary>Changes whenever the password is reset or the account is disabled, which ends every session issued before.</summary>
    public required string SecurityStamp { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; set; }
}
