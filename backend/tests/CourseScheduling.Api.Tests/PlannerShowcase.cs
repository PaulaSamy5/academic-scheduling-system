using System.Net.Http.Json;
using System.Text.Json;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>
/// NOT a normal test: with PLANNER_SHOWCASE_PORT and PLANNER_SHOWCASE_OUT set it fills the THROWAWAY test database with a realistic
/// Business Technology world (levels 1–4, groups, courses, staff with availability, rooms, a lecture split), serves the real app on that
/// port, writes how to sign in to a file, and waits until a stop file appears. Used to drive the planner in a real browser for screenshots.
/// Without those variables it does nothing, so the normal test run is unaffected.
/// </summary>
[Collection("api")]
public class PlannerShowcase(ApiFactory factory)
{
    private static readonly (string Code, string Name, int Level, TeachingComponents Components, string Doctor, string? Ta, bool Business)[] Courses =
    [
        ("COS 101", "Introduction to Computer Science", 1, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Maged", "Mariam", false),
        ("ECO 101", "Introduction to Microeconomics", 1, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Saad", "Gamal", false),
        ("MTH 103", "Mathematics", 1, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Wael", "Omar", false),
        ("IST 103", "Fundamentals of Information Systems", 1, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Reham", "Mariam", false),
        ("MGT 101", "Introduction to Management", 1, TeachingComponents.Lecture, "Dr Sara", null, false),
        ("HM 003", "English Language 1", 1, TeachingComponents.Lecture, "Dr English", null, false),
        ("IST 202", "Information Systems 2", 2, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Ghada", "Paula", false),
        ("STA 204", "Statistics and Probability 2", 2, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Saad", "Omar", false),
        ("ECO 203", "Money and Banking", 2, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Saad", "Gamal", false),
        ("COS 203", "Object Oriented Programming", 2, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Maged", "Paula", false),
        ("MGT 203", "Introduction to HRM", 2, TeachingComponents.Lecture, "Dr Amany", null, false),
        ("STA 305", "Statistical Computing", 3, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Rowaida", "Hend", false),
        ("COS 304", "Data Structures", 3, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Shady", "Hend", false),
        ("DAS 305", "Data Warehouse", 3, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Mona", "Ezz", false),
        ("MGT 306", "Production and Operations Management", 3, TeachingComponents.Lecture, "Dr Heba", null, false),
        ("BIT 406", "Data Security", 4, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Tarek", "Ezz", false),
        ("DAS 409", "Data Mining", 4, CourseComponents.All & ~TeachingComponents.Tutorial, "Dr Shady", "Ola", false),
        ("MKT 404", "E-Marketing", 4, TeachingComponents.Lecture, "Dr Sayed", null, false),
        ("COS 421", "Graduation Project", 4, TeachingComponents.Lecture, "Dr Rowaida", null, false),
        ("ACC 101", "Financial Accounting 1", 1, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Asmaa", "Salem", true),
        ("MTH 101", "Mathematics for Business", 1, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Azza", "Salem", true),
        ("ACC 203", "Intermediate Accounting 1", 2, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Amany", "Mostafa", true),
        ("ACC 401", "Auditing", 4, TeachingComponents.Lecture | TeachingComponents.Tutorial, "Dr Hossam", "Hanin", true),
        ("MKT 401", "Marketing Strategy", 4, TeachingComponents.Lecture, "Dr Pancie", null, true),
    ];

    [Fact]
    public async Task Serve_a_realistic_world_for_the_planner_screenshots()
    {
        var port = Environment.GetEnvironmentVariable("PLANNER_SHOWCASE_PORT");
        var outFile = Environment.GetEnvironmentVariable("PLANNER_SHOWCASE_OUT");
        if (port is null || outFile is null) return;

        var ids = await SeedAsync();
        var http = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var seed = await http.PostAsync("/api/dev-tools/seed-admin", null);
        seed.EnsureSuccessStatusCode();
        var creds = await seed.Content.ReadFromJsonAsync<JsonElement>();
        var login = await http.PostAsJsonAsync("/api/auth/login", new { email = creds.GetProperty("email").GetString(), password = creds.GetProperty("password").GetString() });
        login.EnsureSuccessStatusCode();
        var cookie = string.Join("; ", login.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));

        // the cookie only unlocks a throwaway database that is dropped when this run ends
        var splitCourse = ids.OfferingByCode["COS 101"];
        var plan = await http.SendAsync(new HttpRequestMessage(HttpMethod.Put, $"/api/terms/{ids.TermId}/offerings/{splitCourse}/lecture-split?programId={ids.ProgramId}&level=1")
        {
            Headers = { { "Cookie", cookie } },
            Content = JsonContent.Create(new SaveLectureSplitRequest(0, null, [new LectureBatchInputDto(null, null, ids.Level1Groups.Take(2).ToList()), new LectureBatchInputDto(null, null, ids.Level1Groups.Skip(2).ToList())]), options: ApiFactory.Json),
        });
        plan.EnsureSuccessStatusCode();

        await File.WriteAllTextAsync(outFile, JsonSerializer.Serialize(new { port, cookie, ids.TermId, ids.YearId, ids.ProgramId }));
        var stop = outFile + ".stop";
        for (var i = 0; i < 60 * 60 && !File.Exists(stop); i++) await Task.Delay(1000);
    }

    private sealed record Ids(int TermId, int YearId, int ProgramId, Dictionary<string, int> OfferingByCode, List<int> Level1Groups);

    private async Task<Ids> SeedAsync() => await factory.WithDbAsync(async db =>
    {
        foreach (var (code, type) in new[] { ("B01", RoomType.Lecture), ("G01", RoomType.Lecture), ("101", RoomType.Lecture), ("201", RoomType.Lecture), ("301", RoomType.Lecture), ("103", RoomType.Lecture), ("104", RoomType.Lecture),
                                             ("G03", RoomType.Lab), ("G09", RoomType.Lab), ("B03", RoomType.Lab), ("B04", RoomType.Lab), ("B09", RoomType.Lab) })
        {
            if (!await db.Rooms.AnyAsync(r => r.Code == code)) db.Rooms.Add(new Room { Code = code, Type = type });
        }

        var year = new AcademicYear { StartYear = 2026 };
        var term = new Term { AcademicYear = year, Type = TermType.Fall };
        var program = new AcademicProgram { Name = "Business Technology" };
        var business = new AcademicProgram { Name = "Business" };
        db.AddRange(year, term, program, business);
        await db.SaveChangesAsync();

        var groups = new List<StudentGroup>();
        void AddGroups(int level, params string[] names) => groups.AddRange(names.Select(n => new StudentGroup { AcademicYearId = year.Id, Name = n, ProgramId = program.Id, Level = level }));
        AddGroups(1, "A", "B", "C", "D");
        AddGroups(2, "A", "B", "C");
        AddGroups(3, "A", "B");
        AddGroups(4, "A", "B");
        var businessGroups = new List<StudentGroup>();
        void AddBusiness(int level, params string[] names) => businessGroups.AddRange(names.Select(n => new StudentGroup { AcademicYearId = year.Id, Name = n, ProgramId = business.Id, Level = level }));
        AddBusiness(1, "A", "B");
        AddBusiness(2, "A");
        AddBusiness(4, "A", "B");
        db.Groups.AddRange(groups);
        db.Groups.AddRange(businessGroups);
        await db.SaveChangesAsync();

        var staff = new Dictionary<string, StaffMember>();
        StaffMember Person(string name, StaffRole role, EmploymentType employment = EmploymentType.FullTime, AvailabilityStatus status = AvailabilityStatus.NotSet, params TeachingDay[] days)
        {
            if (staff.TryGetValue(name, out var existing)) return existing;
            var m = new StaffMember { FullName = name, CurrentRole = role, EmploymentType = employment, AvailabilityStatus = status, AvailableDays = days.Select(d => new StaffAvailableDay { Day = d }).ToList() };
            staff[name] = m;
            db.Staff.Add(m);
            return m;
        }

        Person("Dr Shady", StaffRole.Doctor, EmploymentType.PartTime, AvailabilityStatus.Provisional, TeachingDay.Saturday, TeachingDay.Sunday, TeachingDay.Monday);
        Person("Dr Tarek", StaffRole.Doctor, EmploymentType.PartTime, AvailabilityStatus.Confirmed, TeachingDay.Sunday, TeachingDay.Tuesday, TeachingDay.Wednesday);
        Person("Dr Sayed", StaffRole.Doctor, EmploymentType.PartTime, AvailabilityStatus.Confirmed, TeachingDay.Sunday);
        Person("Dr Hossam", StaffRole.Doctor, EmploymentType.PartTime, AvailabilityStatus.Confirmed, TeachingDay.Saturday, TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Wednesday);
        var byCode = new Dictionary<string, int>();
        foreach (var c in Courses)
        {
            var course = new Course { Code = c.Code, Name = c.Name, Components = c.Components, LecturePeriods = 2 };
            var offering = new CourseOffering { Term = term, Course = course };
            offering.Audiences.Add(new OfferingAudience { ProgramId = c.Business ? business.Id : program.Id, Level = c.Level });
            var doctor = Person(c.Doctor, StaffRole.Doctor);
            db.Add(offering);
            await db.SaveChangesAsync();
            byCode[c.Code] = offering.Id;
            db.OfferingStaff.Add(new OfferingStaff { OfferingId = offering.Id, StaffMemberId = doctor.Id, RoleAtAssignment = StaffRole.Doctor, IsPrimaryDoctor = true, Components = TeachingComponents.Lecture });
            if (c.Ta is { } ta)
            {
                var person = Person(ta, StaffRole.TeachingAssistant);
                await db.SaveChangesAsync();
                db.OfferingStaff.Add(new OfferingStaff { OfferingId = offering.Id, StaffMemberId = person.Id, RoleAtAssignment = StaffRole.TeachingAssistant, Components = c.Components & (TeachingComponents.Tutorial | TeachingComponents.Lab) });
            }

            await db.SaveChangesAsync();
        }

        return new Ids(term.Id, year.Id, program.Id, byCode, groups.Where(g => g.Level == 1).Select(g => g.Id).ToList());
    });
}
