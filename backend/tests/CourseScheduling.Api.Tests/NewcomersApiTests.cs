using System.Net;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Api.Features.Offerings;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;

namespace CourseScheduling.Api.Tests;

[Collection("api")]
public class NewcomersApiTests(ApiFactory factory)
{
    private static int _yearCounter = 2160;

    private async Task<(int YearId, int FallTermId, int SpringTermId, int SummerTermId, int ProgramId, int CourseId)> SetupYearAsync()
    {
        var startYear = Interlocked.Increment(ref _yearCounter);
        return await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = startYear };
            var fall = new Term { AcademicYear = year, Type = TermType.Fall };
            var spring = new Term { AcademicYear = year, Type = TermType.Spring };
            var summer = new Term { AcademicYear = year, Type = TermType.Summer };
            var program = new AcademicProgram { Name = $"Program {startYear}" };
            var course = new Course { Code = $"NEW {startYear % 1000:D3}", Name = $"Newcomers Test {startYear}" };
            db.AddRange(year, fall, spring, summer, program, course);
            await db.SaveChangesAsync();
            return (year.Id, fall.Id, spring.Id, summer.Id, program.Id, course.Id);
        });
    }

    [Fact]
    public async Task Creating_newcomers_groups_and_sections_is_rejected_outside_spring_and_without_term()
    {
        var (yearId, fallId, springId, summerId, programId, _) = await SetupYearAsync();
        var http = await factory.SignedInClientAsync();

        // Groups: rejected with no term, Fall, Summer
        foreach (var badTermId in new int?[] { null, fallId, summerId })
        {
            var groupResp = await http.PostAsJsonAsync(
                $"/api/academic-years/{yearId}/groups",
                new SaveGroupRequest("NC-A", null, programId, SchedulingRules.NewcomersLevel, null, null, false, badTermId),
                ApiFactory.Json);
            Assert.Equal(HttpStatusCode.BadRequest, groupResp.StatusCode);

            var secResp = await http.PostAsJsonAsync(
                $"/api/academic-years/{yearId}/sections",
                new SaveSectionRequest("NC-Dept", programId, SchedulingRules.NewcomersLevel, badTermId),
                ApiFactory.Json);
            Assert.Equal(HttpStatusCode.BadRequest, secResp.StatusCode);
        }

        // Groups: allowed in Spring
        var springGroup = await http.PostAsJsonAsync(
            $"/api/academic-years/{yearId}/groups",
            new SaveGroupRequest("NC-A", null, programId, SchedulingRules.NewcomersLevel, null, null, false, springId),
            ApiFactory.Json);
        await Api.Assert200(springGroup);
        var createdGroup = (await springGroup.Content.ReadFromJsonAsync<GroupDto>(ApiFactory.Json))!;
        Assert.Equal(SchedulingRules.NewcomersLevel, createdGroup.Level);
        Assert.Contains("Newcomers", createdGroup.DisplayName);

        // Term filtering on GET /groups
        var springList = (await http.GetFromJsonAsync<List<GroupDto>>($"/api/academic-years/{yearId}/groups?termId={springId}", ApiFactory.Json))!;
        var fallList = (await http.GetFromJsonAsync<List<GroupDto>>($"/api/academic-years/{yearId}/groups?termId={fallId}", ApiFactory.Json))!;
        var summerList = (await http.GetFromJsonAsync<List<GroupDto>>($"/api/academic-years/{yearId}/groups?termId={summerId}", ApiFactory.Json))!;

        Assert.Single(springList, g => g.Id == createdGroup.Id);
        Assert.DoesNotContain(fallList, g => g.Id == createdGroup.Id);
        Assert.DoesNotContain(summerList, g => g.Id == createdGroup.Id);
    }

    [Fact]
    public async Task Newcomers_sections_are_returned_only_in_spring_and_stay_standalone()
    {
        var (yearId, fallId, springId, summerId, programId, _) = await SetupYearAsync();
        var http = await factory.SignedInClientAsync();

        var created = await http.PostAsJsonAsync(
            $"/api/academic-years/{yearId}/sections",
            new SaveSectionRequest("Prep", programId, SchedulingRules.NewcomersLevel, springId),
            ApiFactory.Json);
        await Api.Assert200(created);
        var section = (await created.Content.ReadFromJsonAsync<SectionDto>(ApiFactory.Json))!;
        Assert.Empty(section.AlsoCreatedAtLevels ?? []);

        var springSections = (await http.GetFromJsonAsync<List<SectionDto>>($"/api/academic-years/{yearId}/sections?termId={springId}", ApiFactory.Json))!;
        var fallSections = (await http.GetFromJsonAsync<List<SectionDto>>($"/api/academic-years/{yearId}/sections?termId={fallId}", ApiFactory.Json))!;
        var summerSections = (await http.GetFromJsonAsync<List<SectionDto>>($"/api/academic-years/{yearId}/sections?termId={summerId}", ApiFactory.Json))!;

        Assert.Single(springSections);
        Assert.Empty(fallSections);
        Assert.Empty(summerSections);
    }

    [Fact]
    public async Task Offerings_for_newcomers_are_allowed_only_in_spring_and_terms_stay_isolated()
    {
        var (_, fallId, springId, summerId, programId, courseId) = await SetupYearAsync();
        var http = await factory.SignedInClientAsync();

        // Rejected in Fall and Summer
        foreach (var badTermId in new[] { fallId, summerId })
        {
            var r = await http.PostAsJsonAsync(
                $"/api/terms/{badTermId}/offerings",
                new CreateOfferingRequest(courseId, programId, null, SchedulingRules.NewcomersLevel),
                ApiFactory.Json);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }

        // Allowed in Spring
        var ok = await http.PostAsJsonAsync(
            $"/api/terms/{springId}/offerings",
            new CreateOfferingRequest(courseId, programId, null, SchedulingRules.NewcomersLevel),
            ApiFactory.Json);
        await Api.Assert200(ok);

        // Fall and Summer still have 0 offerings
        var springOfferings = (await http.GetFromJsonAsync<List<OfferingDto>>($"/api/terms/{springId}/offerings", ApiFactory.Json))!;
        var fallOfferings = (await http.GetFromJsonAsync<List<OfferingDto>>($"/api/terms/{fallId}/offerings", ApiFactory.Json))!;
        var summerOfferings = (await http.GetFromJsonAsync<List<OfferingDto>>($"/api/terms/{summerId}/offerings", ApiFactory.Json))!;

        Assert.Single(springOfferings);
        Assert.Empty(fallOfferings);
        Assert.Empty(summerOfferings);
    }
}
