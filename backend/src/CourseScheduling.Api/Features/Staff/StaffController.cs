using System.Net.Mail;
using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace CourseScheduling.Api.Features.Staff;

/// <summary>Doctors and TAs (R-STF-01..06, R-STF-14..16). Never deleted; inactive staff keep their existing assignments.</summary>
[ApiController]
[Route("api/staff")]
public sealed class StaffController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<StaffDto>> List(CancellationToken ct)
    {
        var assignmentCounts = await db.SessionStaff.AsNoTracking()
            .GroupBy(s => s.OfferingStaff.StaffMemberId)
            .Select(g => new { StaffId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.StaffId, x => x.Count, ct);

        var staff = await db.Staff.AsNoTracking().Include(s => s.AvailableDays).OrderBy(s => s.FullName).ToListAsync(ct);
        return staff.Select(s => ToDto(s, assignmentCounts.GetValueOrDefault(s.Id))).ToList();
    }

    /// <summary>Checks whether an email address is valid and available for use by a staff member.</summary>
    [HttpGet("check-email")]
    public async Task<ActionResult<EmailCheckResultDto>> CheckEmail([FromQuery] string? email, [FromQuery] int? excludeId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Ok(new EmailCheckResultDto(true, null));
        }

        var normalized = email.Trim().ToLowerInvariant();
        if (!MailAddress.TryCreate(normalized, out var parsed) || parsed.Address != normalized)
        {
            return Ok(new EmailCheckResultDto(false, $"\"{normalized}\" is not a valid email address."));
        }

        var exists = await db.Staff.AnyAsync(s => s.Email == normalized && s.Id != excludeId, ct);
        if (exists)
        {
            return Ok(new EmailCheckResultDto(false, $"Another staff member already uses {normalized}."));
        }

        return Ok(new EmailCheckResultDto(true, null));
    }

    [HttpPost]
    public async Task<StaffDto> Create(SaveStaffRequest request, CancellationToken ct)
    {
        var (email, name) = await ValidateAsync(request, null, ct);
        var member = new StaffMember { Email = email, FullName = name, CurrentRole = request.Role, EmploymentType = request.EmploymentType };
        ApplyAvailability(member, request);
        db.Staff.Add(member);
        await db.SaveChangesAsync(ct);
        return ToDto(member, 0);
    }

    /// <summary>
    /// A role change only affects new offering assignments; existing ones keep the role they were made with (R-STF-06).
    /// Deactivating keeps existing session assignments, which then show a warning (R-STF-16).
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<StaffDto> Update(int id, SaveStaffRequest request, CancellationToken ct)
    {
        var member = await db.Staff.Include(s => s.AvailableDays).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw BusinessRuleException.NotFound("Staff member");
        var (email, name) = await ValidateAsync(request, id, ct);
        member.Email = email;
        member.FullName = name;
        member.CurrentRole = request.Role;
        member.EmploymentType = request.EmploymentType;
        member.IsActive = request.IsActive ?? member.IsActive;
        ApplyAvailability(member, request);
        await db.SaveChangesAsync(ct);
        var count = await db.SessionStaff.CountAsync(s => s.OfferingStaff.StaffMemberId == id, ct);
        return ToDto(member, count);
    }

    /// <summary>Only allowed with zero Course Offering history (R-STF-15); deactivate otherwise.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var member = await db.Staff.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw BusinessRuleException.NotFound("Staff member");
        // A yearly course assignment is course history too (R-STF-18), so it blocks deleting a person just like an offering does.
        if (await db.CourseYearStaff.AnyAsync(x => x.StaffMemberId == id, ct))
        {
            throw BusinessRuleException.Conflict("This person is assigned to a course for an academic year. Remove that assignment first, or deactivate them instead.");
        }

        if (await db.OfferingStaff.AnyAsync(os => os.StaffMemberId == id, ct))
        {
            throw BusinessRuleException.Conflict($"{member.FullName} is assigned to one or more course offerings and can't be deleted. Deactivate them instead.");
        }

        db.Staff.Remove(member);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Availability (R-STF-17) is only changed when the request carries it, so callers that predate it (and the Excel import,
    /// which never sends it) leave a person's days as they are. Existing sessions are never touched by a change here: they are
    /// re-checked and show a warning if they now fall outside the days.
    /// </summary>
    private static void ApplyAvailability(StaffMember member, SaveStaffRequest request)
    {
        if (request.AvailabilityStatus is null && request.AvailableDays is null)
        {
            return;
        }

        var status = request.AvailabilityStatus ?? member.AvailabilityStatus;
        var days = StaffAvailability.Normalize(request.AvailableDays ?? member.AvailableDays.Select(d => d.Day));
        if (StaffAvailability.Validate(status, days) is { } error)
        {
            throw new BusinessRuleException(error);
        }

        member.AvailabilityStatus = status;
        member.AvailableDays.RemoveAll(d => !days.Contains(d.Day));
        foreach (var day in days.Where(day => member.AvailableDays.All(d => d.Day != day)))
        {
            member.AvailableDays.Add(new StaffAvailableDay { Day = day });
        }
    }

    /// <summary>Email is optional (R-STF-04); when given it is still validated and must be unique.</summary>
    private async Task<(string? Email, string Name)> ValidateAsync(SaveStaffRequest request, int? exceptId, CancellationToken ct)
    {
        string? email = null;
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            email = request.Email.Trim().ToLowerInvariant();
            if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            {
                throw new BusinessRuleException($"\"{email}\" is not a valid email address.");
            }

            if (await db.Staff.AnyAsync(s => s.Email == email && s.Id != exceptId, ct))
            {
                throw BusinessRuleException.Conflict($"Another staff member already uses {email}.");
            }
        }

        return (email, Text.Required(request.FullName, "Full name"));
    }

    /// <summary>Download a clean Excel template for bulk staff import.</summary>
    [HttpGet("import-template")]
    public IActionResult DownloadTemplate()
    {
        var templateRows = new[]
        {
            new Dictionary<string, object>
            {
                { "Name (English)", "Ahmed Mostafa" },
                { "Email (optional)", "ahmed.mostafa@eru.edu.eg" },
                { "Role", "Doctor" },
                { "Employment Type", "Full-time" },
                { "Status", "Active" },
            },
            new Dictionary<string, object>
            {
                { "Name (English)", "Mona Said" },
                { "Email (optional)", "mona.said@eru.edu.eg" },
                { "Role", "Teaching Assistant" },
                { "Employment Type", "Part-time" },
                { "Status", "Active" },
            },
            new Dictionary<string, object>
            {
                { "Name (English)", "Mahmoud Youssef" },
                { "Email (optional)", "" },
                { "Role", "Teaching Assistant" },
                { "Employment Type", "Full-time" },
                { "Status", "Active" },
            },
        };

        var stream = new MemoryStream();
        stream.SaveAs(templateRows);
        stream.Position = 0;

        return File(stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Staff_Import_Template.xlsx");
    }

    /// <summary>
    /// Parses and validates an uploaded Excel file without writing anything (R-STF-01, R-STF-04). A row whose
    /// email already belongs to an existing staff member comes back as "Duplicate" with both the existing and
    /// the uploaded values side by side, so the Scheduler decides per row before anything is saved.
    /// </summary>
    [HttpPost("import-preview")]
    public async Task<StaffImportPreviewResultDto> ImportPreview(IFormFile file, CancellationToken ct)
    {
        var rows = await ReadRowsAsync(file, ct);

        var existing = await db.Staff.AsNoTracking().Where(s => s.Email != null)
            .ToDictionaryAsync(s => s.Email!, s => s, StringComparer.OrdinalIgnoreCase, ct);
        var seenInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var result = new List<StaffImportRowDto>();
        var rowNum = 1; // Row 1 is the header row in Excel
        foreach (var row in rows)
        {
            rowNum++;
            var parsed = ExtractRow(row);
            if (parsed is null) continue; // blank row; skip silently

            var (rawEmail, rawName, rawRole, rawEmploymentType, rawStatus) = parsed.Value;
            var errors = new List<string>();

            // Email is optional (R-STF-04); when blank it is simply left out, never defaulted or guessed.
            string? email = null;
            if (!string.IsNullOrWhiteSpace(rawEmail))
            {
                var candidate = rawEmail.Trim().ToLowerInvariant();
                if (MailAddress.TryCreate(candidate, out var parsedAddress) && parsedAddress.Address == candidate)
                {
                    email = candidate;
                }
                else
                {
                    errors.Add($"\"{rawEmail}\" is not a valid email address.");
                }
            }

            if (string.IsNullOrWhiteSpace(rawName)) errors.Add("Name (English) is missing.");

            var role = ParseRole(rawRole);
            if (role is null) errors.Add($"Role must be \"Doctor\" or \"Teaching Assistant\" (got \"{rawRole}\").");

            var employmentType = ParseEmploymentType(rawEmploymentType, out var employmentTypeError);
            if (employmentTypeError is not null) errors.Add(employmentTypeError);

            var isActive = ParseStatus(rawStatus, out var statusError);
            if (statusError is not null) errors.Add(statusError);

            if (errors.Count > 0)
            {
                result.Add(new StaffImportRowDto(rowNum, "Invalid", string.Join(' ', errors), rawEmail, rawName, null, null, null, null, null, null, null, null));
                continue;
            }

            // Duplicate-email checks only apply when a row actually has an email; blank-email rows can never collide.
            if (email is not null && !seenInFile.Add(email))
            {
                result.Add(new StaffImportRowDto(rowNum, "DuplicateInFile", "This email appears more than once in the uploaded file.", email, rawName!.Trim(), role, employmentType, isActive, null, null, null, null, null));
                continue;
            }

            if (email is not null && existing.TryGetValue(email, out var existingStaff))
            {
                result.Add(new StaffImportRowDto(rowNum, "Duplicate", "A staff member with this email already exists.", email, rawName!.Trim(), role, employmentType, isActive,
                    existingStaff.Id, existingStaff.FullName, existingStaff.CurrentRole, existingStaff.EmploymentType, existingStaff.IsActive));
                continue;
            }

            result.Add(new StaffImportRowDto(rowNum, "New", null, email, rawName!.Trim(), role, employmentType, isActive, null, null, null, null, null));
        }

        return new StaffImportPreviewResultDto(
            result.Count(r => r.Status == "New"),
            result.Count(r => r.Status == "Duplicate"),
            result.Count(r => r.Status is "Invalid" or "DuplicateInFile"),
            result);
    }

    /// <summary>
    /// Commits a previously previewed import. Re-validates at commit time, since the database may have changed
    /// since the preview was shown (e.g. someone else created that email meanwhile).
    /// </summary>
    [HttpPost("import-commit")]
    public async Task<StaffImportCommitResultDto> ImportCommit(StaffImportCommitRequest request, CancellationToken ct)
    {
        var created = new List<StaffImportResultItemDto>();
        var updated = new List<StaffImportResultItemDto>();
        var skipped = new List<StaffImportResultItemDto>();
        var errors = new List<StaffImportResultItemDto>();
        var seenInRequest = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in request.Rows)
        {
            if (row.Action == "Skip")
            {
                skipped.Add(new StaffImportResultItemDto(row.RowNumber, row.Email, row.FullName, "Skipped by the Scheduler."));
                continue;
            }

            string? email = null;
            if (!string.IsNullOrWhiteSpace(row.Email))
            {
                email = row.Email.Trim().ToLowerInvariant();
                if (!MailAddress.TryCreate(email, out var parsedAddress) || parsedAddress.Address != email)
                {
                    errors.Add(new StaffImportResultItemDto(row.RowNumber, row.Email, row.FullName, $"\"{row.Email}\" is not a valid email address."));
                    continue;
                }

                if (!seenInRequest.Add(email))
                {
                    errors.Add(new StaffImportResultItemDto(row.RowNumber, email, row.FullName, "Duplicate email within this import batch."));
                    continue;
                }
            }

            var name = Text.Required(row.FullName, "Full name");
            var existingStaff = email is not null ? await db.Staff.FirstOrDefaultAsync(s => s.Email == email, ct) : null;

            if (row.Action == "Update")
            {
                if (existingStaff is null)
                {
                    errors.Add(new StaffImportResultItemDto(row.RowNumber, email, name, "No existing staff member with this email was found to update."));
                    continue;
                }

                existingStaff.FullName = name;
                existingStaff.CurrentRole = row.Role;
                existingStaff.EmploymentType = row.EmploymentType;
                existingStaff.IsActive = row.IsActive;
                updated.Add(new StaffImportResultItemDto(row.RowNumber, email, name, "Updated existing staff member."));
                continue;
            }

            if (existingStaff is not null)
            {
                errors.Add(new StaffImportResultItemDto(row.RowNumber, email, name, "A staff member with this email already exists. Re-import as an update."));
                continue;
            }

            db.Staff.Add(new StaffMember { Email = email, FullName = name, CurrentRole = row.Role, EmploymentType = row.EmploymentType, IsActive = row.IsActive });
            created.Add(new StaffImportResultItemDto(row.RowNumber, email, name, "Imported successfully."));
        }

        await db.SaveChangesAsync(ct);

        return new StaffImportCommitResultDto(created.Count, updated.Count, skipped.Count, errors.Count, created, updated, skipped, errors);
    }

    private static async Task<List<IDictionary<string, object>>> ReadRowsAsync(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
        {
            throw new BusinessRuleException("Please select a valid Excel (.xlsx) file to upload.");
        }

        var ext = Path.GetExtension(file.FileName);
        if (!string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".xls", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("Unsupported file type. Please upload an Excel (.xlsx) file.");
        }

        using var memoryStream = new MemoryStream();
        await file.CopyToAsync(memoryStream, ct);
        memoryStream.Position = 0;

        List<IDictionary<string, object>> rows;
        try
        {
            rows = memoryStream.Query(useHeaderRow: true).OfType<IDictionary<string, object>>().ToList();
        }
        catch (Exception ex)
        {
            throw new BusinessRuleException($"Unable to parse Excel file: {ex.Message}");
        }

        if (rows.Count == 0)
        {
            throw new BusinessRuleException("The uploaded file contains no data rows.");
        }

        return rows;
    }

    private static (string? Email, string? FullName, string? Role, string? EmploymentType, string? Status)? ExtractRow(IDictionary<string, object> row)
    {
        var email = ExtractValue(row, "Email (optional)", "Email");
        var fullName = ExtractValue(row, "Name (English)", "Name", "FullName", "Full Name");
        var role = ExtractValue(row, "Role");
        var employmentType = ExtractValue(row, "Employment Type", "EmploymentType");
        var status = ExtractValue(row, "Status");

        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(fullName) && string.IsNullOrWhiteSpace(role))
        {
            return null;
        }

        return (email, fullName, role, employmentType, status);
    }

    private static string? ExtractValue(IDictionary<string, object> row, params string[] possibleKeys)
    {
        foreach (var key in row.Keys)
        {
            foreach (var pk in possibleKeys)
            {
                if (string.Equals(key.Trim(), pk, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key.Replace(" ", "").Replace("_", ""), pk.Replace(" ", "").Replace("_", ""), StringComparison.OrdinalIgnoreCase))
                {
                    var val = row[key]?.ToString();
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
        }

        return null;
    }

    private static StaffRole? ParseRole(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var key = raw.Trim().Replace(" ", "").Replace("-", "").ToLowerInvariant();
        return key switch
        {
            "doctor" => StaffRole.Doctor,
            "teachingassistant" or "ta" => StaffRole.TeachingAssistant,
            _ => null,
        };
    }

    /// <summary>Blank Employment Type defaults to Full-time, matching the create/edit form's default.</summary>
    private static EmploymentType ParseEmploymentType(string? raw, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return EmploymentType.FullTime;
        var key = raw.Trim().Replace(" ", "").Replace("-", "").ToLowerInvariant();
        if (key == "fulltime") return EmploymentType.FullTime;
        if (key == "parttime") return EmploymentType.PartTime;
        error = $"Employment Type must be \"Full-time\" or \"Part-time\" (got \"{raw}\").";
        return EmploymentType.FullTime;
    }

    private static bool ParseStatus(string? raw, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        var key = raw.Trim().ToLowerInvariant();
        if (key == "active") return true;
        if (key == "inactive") return false;
        error = $"Status must be \"Active\" or \"Inactive\" (got \"{raw}\").";
        return true;
    }

    private static StaffDto ToDto(StaffMember s, int sessionAssignments) =>
        new(s.Id, s.Email, s.FullName, s.CurrentRole, s.EmploymentType, s.IsActive, sessionAssignments,
            s.AvailabilityStatus, StaffAvailability.Normalize(s.AvailableDays.Select(d => d.Day)));
}

public sealed record StaffDto(
    int Id, string? Email, string FullName, StaffRole Role, EmploymentType EmploymentType, bool IsActive, int SessionAssignments,
    AvailabilityStatus AvailabilityStatus, IReadOnlyList<TeachingDay> AvailableDays);

public sealed record EmailCheckResultDto(bool IsAvailable, string? Reason = null);

/// <summary>AvailabilityStatus / AvailableDays left out (null) keep the person's availability unchanged (R-STF-17).</summary>
public sealed record SaveStaffRequest(
    string? Email, string FullName, StaffRole Role, EmploymentType EmploymentType = EmploymentType.FullTime, bool? IsActive = null,
    AvailabilityStatus? AvailabilityStatus = null, IReadOnlyList<TeachingDay>? AvailableDays = null);

public sealed record StaffImportRowDto(
    int RowNumber,
    string Status, // "New" | "Duplicate" | "DuplicateInFile" | "Invalid"
    string? Message,
    string? Email,
    string? FullName,
    StaffRole? Role,
    EmploymentType? EmploymentType,
    bool? IsActive,
    int? ExistingStaffId,
    string? ExistingFullName,
    StaffRole? ExistingRole,
    EmploymentType? ExistingEmploymentType,
    bool? ExistingIsActive);

public sealed record StaffImportPreviewResultDto(int NewCount, int DuplicateCount, int InvalidCount, IReadOnlyList<StaffImportRowDto> Rows);

public sealed record StaffImportCommitRowDto(
    int RowNumber,
    string? Email,
    string FullName,
    StaffRole Role,
    EmploymentType EmploymentType,
    bool IsActive,
    string Action); // "Create" | "Update" | "Skip"

public sealed record StaffImportCommitRequest(IReadOnlyList<StaffImportCommitRowDto> Rows);

public sealed record StaffImportResultItemDto(int RowNumber, string? Email, string? FullName, string Message);

public sealed record StaffImportCommitResultDto(
    int CreatedCount,
    int UpdatedCount,
    int SkippedCount,
    int ErrorCount,
    IReadOnlyList<StaffImportResultItemDto> Created,
    IReadOnlyList<StaffImportResultItemDto> Updated,
    IReadOnlyList<StaffImportResultItemDto> Skipped,
    IReadOnlyList<StaffImportResultItemDto> Errors);
