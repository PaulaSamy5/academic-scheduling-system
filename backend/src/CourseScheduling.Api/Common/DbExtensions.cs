using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Common;

public static class DbExtensions
{
    private const int TermLockNamespace = 4201;

    /// <summary>
    /// Serialises all timetable writes for one Term (held until the transaction ends), so two schedulers can never
    /// both pass validation and save clashing sessions.
    /// </summary>
    public static Task LockTermAsync(this SchedulingDbContext db, int termId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({TermLockNamespace}, {termId})", ct);
}

public static class Text
{
    /// <summary>Trims a required text value and rejects blanks.</summary>
    public static string Required(string? value, string field)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? throw new BusinessRuleException($"{field} is required.") : trimmed;
    }

    public static string? Optional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
