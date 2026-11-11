using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.Branding;

namespace CourseScheduling.Api.Tests;

/// <summary>R-EXP-02: the names and logos an exported timetable carries are set once by an admin and read by everyone signed in.</summary>
[Collection("api")]
public class BrandingApiTests(ApiFactory factory)
{
    // A real 1x1 PNG and a real 1x1 JPEG header, so the file is recognised by its bytes (not its name).
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    private static MultipartFormDataContent File(byte[] bytes, string name, string type)
    {
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent { { part, "file", name } };
    }

    [Fact]
    public async Task An_admin_saves_names_and_both_logos_and_everyone_can_read_them()
    {
        var http = await factory.SignedInClientAsync();
        var names = await http.PutAsJsonAsync("/api/branding", new SaveBrandingRequest("  Egyptian Russian University ", "Faculty of Business"), ApiFactory.Json);
        await Api.Assert200(names);

        await Api.Assert200(await http.PostAsync("/api/branding/university-logo", File(Png, "uni.png", "image/png")));
        await Api.Assert200(await http.PostAsync("/api/branding/faculty-logo", File(Jpeg, "fac.jpg", "image/jpeg")));

        var info = (await http.GetFromJsonAsync<BrandingDto>("/api/branding", ApiFactory.Json))!;
        Assert.Equal("Egyptian Russian University", info.UniversityName);
        Assert.Equal("Faculty of Business", info.FacultyName);
        Assert.True(info.HasUniversityLogo);
        Assert.True(info.HasFacultyLogo);

        var uni = await http.GetAsync("/api/branding/university-logo");
        Assert.Equal("image/png", uni.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await uni.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/jpeg", (await http.GetAsync("/api/branding/faculty-logo")).Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Anything_that_is_not_a_png_or_jpeg_is_refused_whatever_its_name_says()
    {
        var http = await factory.SignedInClientAsync();
        var svg = System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
        var r = await http.PostAsync("/api/branding/university-logo", File(svg, "logo.png", "image/png"));
        Assert.False(r.IsSuccessStatusCode);
        Assert.Contains("PNG or JPEG", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_logo_over_two_megabytes_is_refused_and_an_unknown_logo_name_is_not_found()
    {
        var http = await factory.SignedInClientAsync();
        var big = new byte[BrandingController.MaxLogoBytes + 10];
        Png.CopyTo(big, 0);
        Assert.False((await http.PostAsync("/api/branding/faculty-logo", File(big, "big.png", "image/png"))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/branding/nonsense-logo")).StatusCode);
    }

    [Fact]
    public async Task A_removed_logo_is_gone()
    {
        var http = await factory.SignedInClientAsync();
        await Api.Assert200(await http.PostAsync("/api/branding/faculty-logo", File(Png, "f.png", "image/png")));
        await Api.Assert200(await http.DeleteAsync("/api/branding/faculty-logo"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/branding/faculty-logo")).StatusCode);
        Assert.False((await http.GetFromJsonAsync<BrandingDto>("/api/branding", ApiFactory.Json))!.HasFacultyLogo);
    }

    [Fact]
    public async Task Nobody_signed_out_can_read_or_change_the_identity()
    {
        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/branding")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/branding", new SaveBrandingRequest("x", "y"))).StatusCode);
    }
}
