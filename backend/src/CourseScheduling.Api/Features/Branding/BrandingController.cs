using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Auth;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Branding;

/// <summary>
/// The university and faculty names and logos shown on exported timetables (R-EXP-02). Anyone signed in can read them (an export needs
/// them); only an admin can change them. Logos are PNG or JPEG, checked by their actual bytes and not by the file name, and small.
/// </summary>
[ApiController]
[Route("api/branding")]
public sealed class BrandingController(SchedulingDbContext db) : ControllerBase
{
    public const int MaxLogoBytes = 2 * 1024 * 1024;

    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];

    [HttpGet]
    public async Task<BrandingDto> Get(CancellationToken ct) => ToDto(await db.Branding.AsNoTracking().FirstOrDefaultAsync(ct));

    [HttpPut]
    [Authorize(Policy = AuthSetup.AdminPolicy)]
    public async Task<BrandingDto> SaveNames(SaveBrandingRequest request, CancellationToken ct)
    {
        var university = request.UniversityName?.Trim() ?? string.Empty;
        var faculty = request.FacultyName?.Trim() ?? string.Empty;
        if (university.Length > 200 || faculty.Length > 200)
        {
            throw new BusinessRuleException("A name can be at most 200 characters.");
        }

        var row = await RowAsync(ct);
        row.UniversityName = university;
        row.FacultyName = faculty;
        row.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    [HttpPost("{which}-logo")]
    [Authorize(Policy = AuthSetup.AdminPolicy)]
    [RequestSizeLimit(MaxLogoBytes + 64 * 1024)]
    public async Task<BrandingDto> UploadLogo(string which, IFormFile file, CancellationToken ct)
    {
        var isUniversity = ParseWhich(which);
        if (file is null || file.Length == 0)
        {
            throw new BusinessRuleException("Choose an image file.");
        }

        if (file.Length > MaxLogoBytes)
        {
            throw new BusinessRuleException("The logo is too large. Use an image under 2 MB.");
        }

        await using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var type = ImageTypeOf(bytes) ?? throw new BusinessRuleException("The logo must be a PNG or JPEG image.");

        var row = await RowAsync(ct);
        if (isUniversity)
        {
            row.UniversityLogo = bytes;
            row.UniversityLogoType = type;
        }
        else
        {
            row.FacultyLogo = bytes;
            row.FacultyLogoType = type;
        }

        row.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    [HttpDelete("{which}-logo")]
    [Authorize(Policy = AuthSetup.AdminPolicy)]
    public async Task<BrandingDto> RemoveLogo(string which, CancellationToken ct)
    {
        var isUniversity = ParseWhich(which);
        var row = await RowAsync(ct);
        if (isUniversity)
        {
            row.UniversityLogo = null;
            row.UniversityLogoType = null;
        }
        else
        {
            row.FacultyLogo = null;
            row.FacultyLogoType = null;
        }

        row.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    [HttpGet("{which}-logo")]
    public async Task<IActionResult> Logo(string which, CancellationToken ct)
    {
        var isUniversity = ParseWhich(which);
        var row = await db.Branding.AsNoTracking().FirstOrDefaultAsync(ct);
        var bytes = isUniversity ? row?.UniversityLogo : row?.FacultyLogo;
        var type = isUniversity ? row?.UniversityLogoType : row?.FacultyLogoType;
        if (bytes is null || type is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=0, must-revalidate";
        return File(bytes, type);
    }

    private static bool ParseWhich(string which) => which switch
    {
        "university" => true,
        "faculty" => false,
        _ => throw BusinessRuleException.NotFound("Logo"),
    };

    /// <summary>"image/png" or "image/jpeg" from the file's own first bytes, or null for anything else (SVG and the like are refused).</summary>
    public static string? ImageTypeOf(byte[] bytes)
    {
        if (bytes.Length > PngMagic.Length && bytes.AsSpan(0, PngMagic.Length).SequenceEqual(PngMagic))
        {
            return "image/png";
        }

        if (bytes.Length > JpegMagic.Length && bytes.AsSpan(0, JpegMagic.Length).SequenceEqual(JpegMagic))
        {
            return "image/jpeg";
        }

        return null;
    }

    private async Task<InstitutionBranding> RowAsync(CancellationToken ct)
    {
        var row = await db.Branding.FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new InstitutionBranding { Id = 1 };
            db.Branding.Add(row);
        }

        return row;
    }

    private static BrandingDto ToDto(InstitutionBranding? r) => new(
        r?.UniversityName ?? string.Empty, r?.FacultyName ?? string.Empty,
        r?.UniversityLogo is not null, r?.FacultyLogo is not null,
        (r?.UpdatedAtUtc ?? DateTime.MinValue).Ticks);
}

/// <summary><c>Version</c> changes whenever anything is saved, so a page can ask for a logo again only when it has changed.</summary>
public sealed record BrandingDto(string UniversityName, string FacultyName, bool HasUniversityLogo, bool HasFacultyLogo, long Version);

public sealed record SaveBrandingRequest(string? UniversityName, string? FacultyName);
