using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.AcademicYears;

[ApiController]
[Route("api/academic-years")]
public sealed class AcademicYearsController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<AcademicYearDto>> List(CancellationToken ct)
    {
        var years = await db.AcademicYears.AsNoTracking().Include(y => y.Terms).OrderByDescending(y => y.StartYear).ToListAsync(ct);
        return years.Select(ToDto).ToList();
    }

    [HttpPost]
    public async Task<AcademicYearDto> Create(CreateAcademicYearRequest request, CancellationToken ct)
    {
        if (request.StartYear is < 2000 or > 2200)
        {
            throw new BusinessRuleException("Enter a valid starting year, e.g. 2026 for 2026/2027.");
        }

        if (await db.AcademicYears.AnyAsync(y => y.StartYear == request.StartYear, ct))
        {
            throw BusinessRuleException.Conflict($"Academic year {request.StartYear}/{request.StartYear + 1} already exists.");
        }

        var year = new AcademicYear { StartYear = request.StartYear };
        db.AcademicYears.Add(year);
        await db.SaveChangesAsync(ct);
        return ToDto(year);
    }
    
    [HttpPost("{yearId:int}/terms")]
    public async Task<TermDto> AddTerm(int yearId, CreateTermRequest request, CancellationToken ct)
    {
        var year = await db.AcademicYears.Include(y => y.Terms).FirstOrDefaultAsync(y => y.Id == yearId, ct)
            ?? throw BusinessRuleException.NotFound("Academic year");
        if (year.Terms.Any(t => t.Type == request.Type))
        {
            throw BusinessRuleException.Conflict($"{year.Label} already has a {request.Type} term.");
        }

        var term = new Term { AcademicYearId = yearId, Type = request.Type };
        db.Terms.Add(term);
        await db.SaveChangesAsync(ct);
        return ToDto(term, year);
    }

    [HttpGet("/api/terms/{termId:int}")]
    public async Task<TermDto> GetTerm(int termId, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");
        return ToDto(term, term.AcademicYear);
    }

    private static AcademicYearDto ToDto(AcademicYear y) =>
        new(y.Id, y.StartYear, y.Label, y.Terms.OrderBy(t => t.Type).Select(t => ToDto(t, y)).ToList());

    private static TermDto ToDto(Term t, AcademicYear y) =>
        new(t.Id, y.Id, y.Label, t.Type, $"{t.Type} {y.Label}", SchedulingRules.MaxPeriodsPerSession(t.Type));
}

public sealed record AcademicYearDto(int Id, int StartYear, string Label, IReadOnlyList<TermDto> Terms);

public sealed record TermDto(int Id, int AcademicYearId, string AcademicYearLabel, TermType Type, string Label, int MaxPeriodsPerSession);

public sealed record CreateAcademicYearRequest(int StartYear);

public sealed record CreateTermRequest(TermType Type);
