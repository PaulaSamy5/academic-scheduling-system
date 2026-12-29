using CourseScheduling.Api.Features.CourseStaff;
using System.Globalization;
using System.Text.RegularExpressions;
using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace CourseScheduling.Api.Features.CourseAudienceImport;

/// <summary>
/// Imports the "Course &amp; Audience Import Template" workbook (see docs/COURSE-AUDIENCE-IMPORT.md): which courses
/// exist (Course Catalog) and who takes each one this term (Audience Mapping). Two steps, like the PDF timetable
/// import: <see cref="PreviewAsync"/> reports what would happen and writes nothing; <see cref="CommitAsync"/> builds
/// the very same plan and writes it in one transaction.
///
/// Deliberate limits: Departments and Specializations are only ever matched against the structure that exists for the
/// term's academic year, never created; a row that can't be matched is reported and skipped unless the user points it
/// at a real option. The Teaching Pattern sheet is not read at all (see <see cref="TeachingPatternNote"/>).
/// Nothing existing is overwritten: courses are matched by code and keep their names, and audiences that are already
/// there are left alone, so importing the same workbook again changes nothing.
/// </summary>
public sealed class CourseAudienceImportService(SchedulingDbContext db, CourseCodeFormat codeFormat)
{
    public const string TeachingPatternNote =
        "The “Teaching Pattern” sheet is not imported. There is nowhere in the system to store teaching types, parallel " +
        "sections or meeting counts, and every count cell in the template is empty. No timetable sessions are created.";

    private const string CatalogSheet = "Course Catalog";
    private const string AudienceSheet = "Audience Mapping";
    private const string Skip = "skip";

    // ── public API ───────────────────────────────────────────────────────────────────────────

    public async Task<AudienceImportPreviewDto> PreviewAsync(
        int termId, Stream file, string fileName, IReadOnlyList<AudienceImportResolutionDto> resolutions, CancellationToken ct)
    {
        var plan = await BuildPlanAsync(termId, file, resolutions, ct);
        return plan.ToPreview(fileName);
    }

    public async Task<AudienceImportCommitResultDto> CommitAsync(
        int termId, Stream file, IReadOnlyList<AudienceImportResolutionDto> resolutions, CancellationToken ct)
    {
        var plan = await BuildPlanAsync(termId, file, resolutions, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var coursesCreated = 0;
        var courseByCode = new Dictionary<string, Course>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in plan.Courses.Values.Where(c => c.Status == "New"))
        {
            var course = new Course { Code = entry.Code, Name = entry.Name! };
            db.Courses.Add(course);
            courseByCode[entry.Code] = course;
            coursesCreated++;
        }

        var offeringsCreated = 0;
        var added = 0;
        var offerings = new Dictionary<string, CourseOffering>(StringComparer.OrdinalIgnoreCase);
        foreach (var (courseCode, key) in plan.ToAdd)
        {
            if (!offerings.TryGetValue(courseCode, out var offering))
            {
                var entry = plan.Courses[courseCode];
                offering = entry.Offering;
                if (offering is null)
                {
                    offering = new CourseOffering { TermId = plan.Term.Id };
                    if (entry.Existing is { } existing)
                    {
                        offering.CourseId = existing.Id;
                    }
                    else
                    {
                        offering.Course = courseByCode[entry.Code];
                    }

                    db.Offerings.Add(offering);
                    offeringsCreated++;
                    // R-STF-18: a new offering starts with the course's staff for this academic year (only for a course that already exists).
                    if (entry.Existing is { } existingCourse)
                    {
                        await YearStaffSync.AddDefaultsToNewOfferingAsync(db, offering, existingCourse, plan.Term.AcademicYearId, ct);
                    }
                }

                offerings[courseCode] = offering;
            }

            offering.Audiences.Add(new OfferingAudience
            {
                ProgramId = key.ProgramId,
                Level = key.Level,
                SectionId = key.SectionId,
                SpecializationId = key.SpecializationId,
            });
            added++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var totals = plan.Totals();
        return new AudienceImportCommitResultDto(
            coursesCreated, offeringsCreated, added, totals.AudiencesAlreadyThere,
            totals.NeedsChoice + totals.Conflicts + totals.Errors + totals.Skipped);
    }

    // ── planning ─────────────────────────────────────────────────────────────────────────────

    private async Task<Plan> BuildPlanAsync(
        int termId, Stream file, IReadOnlyList<AudienceImportResolutionDto> resolutions, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");

        var bytes = new MemoryStream();
        await file.CopyToAsync(bytes, ct);
        var catalogRows = ReadSheet(bytes, CatalogSheet, ["course code", "course name"]);
        var audienceRows = ReadSheet(bytes, AudienceSheet, ["course code", "program", "level", "audience type"]);

        var programs = await db.Programs.AsNoTracking().ToListAsync(ct);
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicYearId == term.AcademicYearId).ToListAsync(ct);
        var specializations = await db.Specializations.AsNoTracking().Include(s => s.Section).ToListAsync(ct);
        var dbCourses = await db.Courses.AsNoTracking().ToListAsync(ct);
        var offerings = await db.Offerings.Include(o => o.Audiences).Where(o => o.TermId == termId).ToListAsync(ct);

        var plan = new Plan(term, programs, sections, specializations);
        var choices = resolutions.Where(r => !IsCatalog(r)).GroupBy(r => r.Row).ToDictionary(g => g.Key, g => g.Last().Choice);
        var importAnyway = resolutions.Where(r => IsCatalog(r) && r.Choice == "import").Select(r => r.Row).ToHashSet();

        // Course Catalog ──────────────────────────────────────────────────────────────────────
        var dbByCode = dbCourses.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        foreach (var row in catalogRows)
        {
            var rawCode = row.Text("course code");
            if (rawCode is null && row.Text("course name") is null)
            {
                continue;
            }

            var name = row.Text("course name");
            var notes = row.Text("review notes");
            if (rawCode is null)
            {
                plan.CourseRows.Add(new ImportCourseRowDto(row.Number, "", name, "Error", "The course code is empty."));
                continue;
            }

            var code = CourseCodeFormat.Normalize(rawCode);
            if (!codeFormat.IsValid(code))
            {
                plan.CourseRows.Add(new ImportCourseRowDto(row.Number, rawCode, name, "Error",
                    $"“{rawCode}” is not a valid course code (expected something like “COS 203”)."));
                continue;
            }

            if (plan.Courses.ContainsKey(code))
            {
                plan.CourseRows.Add(new ImportCourseRowDto(row.Number, code, name, "Skipped", "This code appears more than once in the sheet; the first row is used."));
                continue;
            }

            var flag = notes is null ? null : $"Flagged in the template for review: {notes}";
            if (dbByCode.TryGetValue(code, out var existing))
            {
                var differs = name is not null && !string.Equals(Collapse(name), Collapse(existing.Name), StringComparison.OrdinalIgnoreCase);
                var message = differs ? $"Already in the catalogue as “{existing.Name}”; the name in the file (“{name}”) is not used." : null;
                plan.AddCourse(new CourseEntry(code, existing.Name, "Exists", Join(message, flag)) { Existing = existing }, row.Number, name);
            }
            else if (name is null)
            {
                plan.AddCourse(new CourseEntry(code, null, "Error", "New course with no name in the file; a name is required, so it was not created."), row.Number, null);
            }
            else if (name.Length > 200)
            {
                plan.AddCourse(new CourseEntry(code, name, "Error", "The course name is longer than 200 characters."), row.Number, name);
            }
            else if (flag is not null && !importAnyway.Contains(row.Number))
            {
                // New and flagged for review in the template: not created (and nothing is assigned to it) until chosen.
                plan.AddCourse(new CourseEntry(code, name, "Review", $"{flag} Held back: it is not created until you choose to import it."), row.Number, name);
            }
            else
            {
                plan.AddCourse(new CourseEntry(code, name, "New", flag), row.Number, name);
            }
        }

        // Existing courses that are not on the catalogue sheet can still be audience targets.
        foreach (var course in dbCourses.Where(c => !plan.Courses.ContainsKey(c.Code)))
        {
            plan.Courses[course.Code] = new CourseEntry(course.Code, course.Name, "Exists", null) { Existing = course };
        }

        foreach (var offering in offerings)
        {
            var course = dbCourses.First(c => c.Id == offering.CourseId);
            plan.Courses[course.Code].Offering = offering;
            plan.Audiences[course.Code] = offering.Audiences
                .Select(a => new HeldAudience(a.ProgramId, a.Level, a.SectionId, a.SpecializationId, null)).ToList();
        }

        // Audience Mapping ────────────────────────────────────────────────────────────────────
        foreach (var row in audienceRows)
        {
            var rawCode = row.Text("course code");
            if (rawCode is null)
            {
                continue;
            }

            var programText = row.Text("program");
            var typeText = row.Text("audience type");
            var departmentText = row.Text("department");
            var specializationText = row.Text("specialization");
            var levelText = row.Text("level");
            var asWritten = string.Join(" · ", new[]
            {
                programText ?? "(no program)",
                levelText is null ? "(no level)" : $"L{levelText}",
                typeText ?? "(no type)",
                departmentText is null ? null : $"Dept: {departmentText}",
                specializationText is null ? null : $"Spec: {specializationText}",
            }.Where(s => s is not null));

            // A row the user pointed at a real option keeps that row's options, so the choice can be changed later.
            IReadOnlyList<ImportChoiceDto>? keptOptions = null;
            ImportChoiceDto? keptSuggestion = null;

            ImportAudienceRowDto Make(string status, string? message, AudienceKey? resolved = null,
                IReadOnlyList<ImportChoiceDto>? options = null, ImportChoiceDto? suggested = null, string? chosen = null) =>
                new(row.Number, CourseCodeFormat.Normalize(rawCode), asWritten, status,
                    resolved is null ? null : plan.Describe(resolved), message,
                    options ?? (chosen is not null ? keptOptions : null) ?? [],
                    suggested ?? (chosen is not null ? keptSuggestion : null), chosen);

            var code = CourseCodeFormat.Normalize(rawCode);
            if (!plan.Courses.TryGetValue(code, out var courseEntry))
            {
                plan.AudienceRows.Add(Make("Error", $"Course {code} is in neither the Course Catalog sheet nor the system."));
                continue;
            }

            if (courseEntry.Status == "Review")
            {
                plan.AudienceRows.Add(Make("Skipped", $"Course {code} is held back for review (flagged in the template), so nothing is assigned to it yet."));
                continue;
            }

            if (courseEntry.Status == "Error")
            {
                plan.AudienceRows.Add(Make("Error", $"Course {code} can't be used: {courseEntry.Message}"));
                continue;
            }

            if (courseEntry.Existing is { IsActive: false })
            {
                plan.AudienceRows.Add(Make("Error", $"Course {code} is inactive and can't be offered."));
                continue;
            }

            var active = row.Text("active");
            if (active is not null && Regex.IsMatch(active, "^(no|n|false|0|inactive)$", RegexOptions.IgnoreCase))
            {
                plan.AudienceRows.Add(Make("Skipped", "Marked Active = No in the file."));
                continue;
            }

            var outcome = plan.Resolve(programText, levelText, typeText, departmentText, specializationText);
            string? chosenKey = null;
            if (outcome.NeedsChoice && choices.TryGetValue(row.Number, out var choice))
            {
                keptOptions = outcome.Options;
                keptSuggestion = outcome.Suggested;
                if (choice == Skip)
                {
                    plan.AudienceRows.Add(Make("Skipped", "Skipped by you.", chosen: Skip));
                    continue;
                }

                var picked = outcome.Options.FirstOrDefault(o => o.Key == choice);
                if (picked is not null)
                {
                    outcome = Outcome.Done(plan.FromKey(picked.Key, outcome.ProgramId!.Value, outcome.Level!.Value));
                    chosenKey = picked.Key;
                }
            }

            if (outcome.Error is not null)
            {
                plan.AudienceRows.Add(Make("Error", outcome.Error));
                continue;
            }

            if (outcome.NeedsChoice)
            {
                plan.AudienceRows.Add(Make("NeedsChoice", outcome.Message, null, outcome.Options, outcome.Suggested));
                continue;
            }

            var key = outcome.Resolved!;
            var held = plan.Audiences.TryGetValue(code, out var list) ? list : plan.Audiences[code] = [];
            if (held.Any(h => h.Same(key)))
            {
                plan.AudienceRows.Add(Make("AlreadyThere", "Already assigned to this course this term.", key, chosen: chosenKey));
                continue;
            }

            var clash = held.FirstOrDefault(h => AudienceOverlap.Overlaps(h.Scope, key.Scope));
            if (clash is not null)
            {
                var where = clash.FromRow is { } r ? $"row {r} of this file" : "this course's existing audience";
                plan.AudienceRows.Add(Make("Conflict",
                    $"Overlaps {plan.Describe(clash.Key)} ({where}). One course can't reach the same students twice.", key, chosen: chosenKey));
                continue;
            }

            held.Add(new HeldAudience(key.ProgramId, key.Level, key.SectionId, key.SpecializationId, row.Number));
            plan.AudienceRows.Add(Make("WillAdd", outcome.Note, key, chosen: chosenKey));
            plan.ToAdd.Add((code, key));
            courseEntry.GainsAudience = true;
        }

        return plan;
    }

    // ── reading the workbook ──────────────────────────────────────────────────────────────────

    private sealed record SheetRow(int Number, Dictionary<string, object?> Cells)
    {
        public string? Text(string header)
        {
            if (!Cells.TryGetValue(header, out var value) || value is null)
            {
                return null;
            }

            var text = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }

    private static List<SheetRow> ReadSheet(MemoryStream bytes, string sheetName, string[] required)
    {
        bytes.Position = 0;
        var names = MiniExcel.GetSheetNames(bytes);
        var actual = names.FirstOrDefault(n => string.Equals(n.Trim(), sheetName, StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessRuleException($"The workbook has no “{sheetName}” sheet. Use the official template (Download template).");

        bytes.Position = 0;
        List<IDictionary<string, object>> raw;
        try
        {
            raw = bytes.Query(useHeaderRow: true, sheetName: actual).OfType<IDictionary<string, object>>().ToList();
        }
        catch (Exception ex)
        {
            throw new BusinessRuleException($"Unable to read the “{sheetName}” sheet: {ex.Message}");
        }

        var rows = new List<SheetRow>();
        for (var i = 0; i < raw.Count; i++)
        {
            var cells = raw[i].ToDictionary(kv => Collapse(kv.Key).ToLowerInvariant(), kv => (object?)kv.Value);
            if (i == 0)
            {
                var missing = required.Where(h => !cells.ContainsKey(h)).ToList();
                if (missing.Count > 0)
                {
                    throw new BusinessRuleException(
                        $"The “{sheetName}” sheet is missing the column(s): {string.Join(", ", missing)}. Use the official template.");
                }
            }

            rows.Add(new SheetRow(i + 2, cells));
        }

        if (rows.Count == 0)
        {
            // An empty sheet has no header row to check; report the columns that are expected.
            throw new BusinessRuleException($"The “{sheetName}” sheet has no data rows.");
        }

        return rows;
    }

    private static bool IsCatalog(AudienceImportResolutionDto r) => string.Equals(r.Sheet, "catalog", StringComparison.OrdinalIgnoreCase);

    private static string Collapse(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    private static string Norm(string s) => Collapse(s).ToLowerInvariant();

    private static string? Join(params string?[] parts)
    {
        var text = string.Join(" ", parts.Where(p => !string.IsNullOrEmpty(p)));
        return text.Length == 0 ? null : text;
    }

    // ── the plan ──────────────────────────────────────────────────────────────────────────────

    private sealed class CourseEntry(string code, string? name, string status, string? message)
    {
        public string Code { get; } = code;
        public string? Name { get; } = name;
        public string Status { get; } = status;
        public string? Message { get; } = message;
        public Course? Existing { get; init; }
        public CourseOffering? Offering { get; set; }
        public bool GainsAudience { get; set; }
    }

    /// <summary>A resolved audience: Common (no program), or a program at a level, optionally narrowed.</summary>
    private sealed record AudienceKey(int? ProgramId, int? Level, int? SectionId, int? SpecializationId)
    {
        public AudienceScope Scope => new(ProgramId, Level, SectionId);
    }

    private sealed record HeldAudience(int? ProgramId, int? Level, int? SectionId, int? SpecializationId, int? FromRow)
    {
        public AudienceScope Scope => new(ProgramId, Level, SectionId);
        public AudienceKey Key => new(ProgramId, Level, SectionId, SpecializationId);
        public bool Same(AudienceKey k) => ProgramId == k.ProgramId && Level == k.Level && SectionId == k.SectionId && SpecializationId == k.SpecializationId;
    }

    private sealed class Outcome
    {
        public AudienceKey? Resolved { get; init; }
        public string? Error { get; init; }
        public string? Message { get; init; }
        public string? Note { get; init; }
        public bool NeedsChoice { get; init; }
        public int? ProgramId { get; init; }
        public int? Level { get; init; }
        public List<ImportChoiceDto> Options { get; init; } = [];
        public ImportChoiceDto? Suggested { get; init; }

        public static Outcome Done(AudienceKey key, string? note = null) => new() { Resolved = key, Note = note };
        public static Outcome Fail(string error) => new() { Error = error };
    }

    private sealed class Plan(Term term, List<AcademicProgram> programs, List<StudentGroupSection> sections, List<Specialization> specializations)
    {
        public Term Term { get; } = term;
        public Dictionary<string, CourseEntry> Courses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<HeldAudience>> Audiences { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ImportCourseRowDto> CourseRows { get; } = [];
        public List<ImportAudienceRowDto> AudienceRows { get; } = [];
        /// <summary>The audiences that will be written, in file order.</summary>
        public List<(string CourseCode, AudienceKey Key)> ToAdd { get; } = [];

        public void AddCourse(CourseEntry entry, int row, string? writtenName)
        {
            Courses[entry.Code] = entry;
            CourseRows.Add(new ImportCourseRowDto(row, entry.Code, entry.Name ?? writtenName, entry.Status, entry.Message));
        }

        // Resolving one audience row against the structure of the term's academic year.
        public Outcome Resolve(string? programText, string? levelText, string? typeText, string? departmentText, string? specializationText)
        {
            if (typeText is null)
            {
                return Outcome.Fail("The Audience Type is empty (use Common / General, Program-wide, Department or Specialization).");
            }

            var type = Norm(typeText);
            var kind = type.Contains("common") || type.Contains("general") ? "common"
                : type.StartsWith("program") ? "program"
                : type.StartsWith("department") ? "department"
                : type.StartsWith("specialization") ? "specialization"
                : null;
            if (kind is null)
            {
                return Outcome.Fail($"Unknown Audience Type “{typeText}” (use Common / General, Program-wide, Department or Specialization).");
            }

            var isNewcomers = levelText is not null && Norm(levelText).Contains("newcomer");
            int level;
            if (isNewcomers)
            {
                level = SchedulingRules.NewcomersLevel;
            }
            else
            {
                var levelMatch = levelText is null ? null : Regex.Match(levelText, @"\d+");
                if (levelMatch is not { Success: true } || !SchedulingRules.IsValidLevel(int.Parse(levelMatch.Value, CultureInfo.InvariantCulture)))
                {
                    return Outcome.Fail(levelText is null ? "The Level is empty (it is required)." : $"“{levelText}” is not a valid Level (Newcomers or 1–4).");
                }

                level = int.Parse(levelMatch.Value, CultureInfo.InvariantCulture);
            }

            if (!SchedulingRules.IsLevelAllowedInTerm(level, Term.Type))
            {
                return Outcome.Fail("Newcomers is only available in the Spring term.");
            }

            if (kind == "common" && programText is null)
            {
                return Outcome.Done(new AudienceKey(null, level, null, null), null);
            }

            if (programText is null)
            {
                return Outcome.Fail("The Program is empty (it is required for anything other than Common / General).");
            }

            var program = programs.FirstOrDefault(p => Norm(p.Name) == Norm(programText));
            if (program is null)
            {
                return Outcome.Fail($"Program “{programText}” does not exist. Known programs: {string.Join(", ", programs.Select(p => p.Name))}.");
            }

            if (!program.IsActive)
            {
                return Outcome.Fail($"Program “{program.Name}” is inactive.");
            }

            var depts = sections.Where(s => s.ProgramId == program.Id && s.Level == level).ToList();

            if (kind == "common")
            {
                return Outcome.Done(new AudienceKey(program.Id, level, null, null),
                    "“Common / General” with a program is imported as program-wide for that program.");
            }

            if (kind == "program")
            {
                return departmentText is not null || specializationText is not null
                    ? Outcome.Fail("Audience Type is Program-wide but a Department or Specialization is filled in. Change the type or clear the cells.")
                    : Outcome.Done(new AudienceKey(program.Id, level, null, null));
            }

            if (kind == "department")
            {
                if (specializationText is not null)
                {
                    return Outcome.Fail("Audience Type is Department but a Specialization is filled in. Use the Specialization type to narrow to one.");
                }

                var match = departmentText is null ? null : depts.FirstOrDefault(d => Norm(d.Name) == Norm(departmentText));
                return match is not null
                    ? Outcome.Done(new AudienceKey(program.Id, level, match.Id, null))
                    : NeedChoice(program, level, depts,
                        departmentText is null ? "The Department is empty." : $"Department “{departmentText}” doesn't exist for {program.Name} · Level {level} in this academic year.",
                        departmentText);
            }

            // Specialization: it always sits inside a department.
            if (specializationText is null)
            {
                return Outcome.Fail("Audience Type is Specialization but the Specialization cell is empty.");
            }

            if (departmentText is not null)
            {
                var dept = depts.FirstOrDefault(d => Norm(d.Name) == Norm(departmentText));
                if (dept is null)
                {
                    return NeedChoice(program, level, depts, $"Department “{departmentText}” doesn't exist for {program.Name} · Level {level} in this academic year.", departmentText);
                }

                var spec = SpecsOf(dept).FirstOrDefault(s => Norm(s.Name) == Norm(specializationText));
                return spec is not null
                    ? Outcome.Done(new AudienceKey(program.Id, level, dept.Id, spec.Id))
                    : NeedChoice(program, level, depts, $"“{dept.Name}” has no specialization “{specializationText}” available at Level {level}.", specializationText);
            }

            // No department given: a specialization name that exists in exactly one department identifies it.
            var candidates = depts
                .SelectMany(d => SpecsOf(d).Where(s => Norm(s.Name) == Norm(specializationText)).Select(s => (Dept: d, Spec: s)))
                .ToList();
            if (candidates.Count == 1)
            {
                return Outcome.Done(new AudienceKey(program.Id, level, candidates[0].Dept.Id, candidates[0].Spec.Id),
                    $"Specialization “{specializationText}” belongs to department “{candidates[0].Dept.Name}”.");
            }

            return NeedChoice(program, level, depts,
                candidates.Count > 1
                    ? $"“{specializationText}” exists in more than one department of {program.Name} at Level {level}; the sheet doesn't say which."
                    : $"No specialization “{specializationText}” exists for {program.Name} at Level {level}.",
                specializationText);
        }

        private IEnumerable<Specialization> SpecsOf(StudentGroupSection dept) =>
            specializations.Where(s => s.IsActive && SpecializationScope.IsAvailableIn(s.Section, s.MinimumLevel, dept));

        private Outcome NeedChoice(AcademicProgram program, int level, List<StudentGroupSection> depts, string message, string? written)
        {
            var options = new List<ImportChoiceDto> { new("program", $"Program-wide ({program.Name}, {SchedulingRules.FormatLevel(level)})") };
            foreach (var d in depts.OrderBy(d => d.Name))
            {
                options.Add(new($"dept:{d.Id}", $"Department: {d.Name}"));
                foreach (var s in SpecsOf(d).OrderBy(s => s.Name))
                {
                    options.Add(new($"spec:{d.Id}:{s.Id}", $"{d.Name} → {s.Name}"));
                }
            }

            ImportChoiceDto? suggested = null;
            if (written is not null)
            {
                // Only an exact match, or a name that the department's name starts with, and only when unique.
                var byName = depts.Where(d => Norm(d.Name) == Norm(written)).ToList();
                if (byName.Count == 0)
                {
                    byName = depts.Where(d => Norm(d.Name).StartsWith(Norm(written) + " ")).ToList();
                }

                if (byName.Count == 1)
                {
                    suggested = options.First(o => o.Key == $"dept:{byName[0].Id}");
                }
            }

            options.Add(new(Skip, "Skip this row"));
            return new Outcome
            {
                NeedsChoice = true, Message = message, Options = options, Suggested = suggested,
                ProgramId = program.Id, Level = level,
            };
        }

        public AudienceKey FromKey(string key, int programId, int level)
        {
            var parts = key.Split(':');
            return parts[0] switch
            {
                "dept" => new AudienceKey(programId, level, int.Parse(parts[1], CultureInfo.InvariantCulture), null),
                "spec" => new AudienceKey(programId, level, int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture)),
                _ => new AudienceKey(programId, level, null, null),
            };
        }

        public string Describe(AudienceKey k)
        {
            var levelLabel = k.Level is { } l ? SchedulingRules.FormatLevel(l) : "every level";
            if (k.ProgramId is null)
            {
                return $"Common · {levelLabel}";
            }

            var parts = new List<string?>
            {
                programs.FirstOrDefault(p => p.Id == k.ProgramId)?.Name,
                levelLabel,
                k.SectionId is { } s ? $"Department {sections.FirstOrDefault(x => x.Id == s)?.Name ?? $"#{s}"}" : null,
                k.SpecializationId is { } sp ? $"Specialization {specializations.FirstOrDefault(x => x.Id == sp)?.Name ?? $"#{sp}"}" : null,
            };
            return string.Join(" · ", parts.Where(p => p is not null));
        }

        public AudienceImportTotalsDto Totals()
        {
            int Count(string status) => AudienceRows.Count(r => r.Status == status);
            var withAudience = Courses.Values.Where(c => c.GainsAudience).ToList();
            var offeringsToCreate = withAudience.Count(c => c.Offering is null);
            return new AudienceImportTotalsDto(
                Courses.Values.Count(c => c.Status == "New"),
                CourseRows.Count(r => r.Status == "Exists"),
                CourseRows.Count(r => r.Status is "Error" or "Skipped" or "Review"),
                offeringsToCreate,
                Count("WillAdd"),
                Count("AlreadyThere"),
                Count("NeedsChoice"),
                Count("Conflict"),
                Count("Error"),
                Count("Skipped"));
        }

        public AudienceImportPreviewDto ToPreview(string fileName) =>
            new(fileName, $"{Term.Type} {Term.AcademicYear.Label}", Totals(), CourseRows, AudienceRows, TeachingPatternNote);
    }
}
