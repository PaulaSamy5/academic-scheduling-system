using System.Text.Json.Serialization;
using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Auth;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Api.Features.TimetableImport;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Hosting platforms hand the database over as one DATABASE_URL (postgresql://user:password@host:port/database); locally it is the
// ConnectionStrings:Default user-secret. Neither is ever stored in the repository.
var connectionString = ConnectionStrings.FromDatabaseUrl(builder.Configuration["DATABASE_URL"])
    ?? builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "Connection string 'Default' is missing. Set it with: dotnet user-secrets set \"ConnectionStrings:Default\" \"Host=localhost;Port=5432;Database=course_scheduling;Username=postgres;Password=...\"");

// Hosting platforms say which port to listen on through PORT.
if (builder.Configuration["PORT"] is { Length: > 0 } port && builder.Configuration["ASPNETCORE_URLS"] is null)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.AddSchedulingDatabase(connectionString);
builder.Services.AddSchedulingAuth(builder.Configuration, builder.Environment);

// The keys that protect sign-in cookies live in the database (not on the host's disk), so signing in survives restarts, sleep and
// redeploys. The application name keeps them tied to this app.
builder.Services.AddDataProtection().SetApplicationName("CourseScheduling").PersistKeysToDbContext<SchedulingDbContext>();
builder.Services.Configure<SchedulingOptions>(builder.Configuration.GetSection(SchedulingOptions.SectionName));
builder.Services.AddSingleton(sp =>
    new CourseCodeFormat(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SchedulingOptions>>().Value.CourseCodePattern));
builder.Services.AddScoped<TimetableLoader>();
builder.Services.AddScoped<SchedulingService>();
builder.Services.AddScoped<CourseScheduling.Api.Features.Planner.PlannerService>();
builder.Services.AddScoped<CourseScheduling.Api.Features.Planner.PlannerChatService>();
builder.Services.AddScoped<CourseScheduling.Api.Features.LectureSplitting.LectureSplitService>();
builder.Services.AddScoped<TimetableImportService>();
builder.Services.AddScoped<CourseScheduling.Api.Features.ExcelTimetableImport.ExcelTimetableImportService>();
builder.Services.AddScoped<CourseScheduling.Api.Features.CourseAudienceImport.CourseAudienceImportService>();

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// ProblemDetails (e.g. a rejected placement's issue list) is written with the HTTP JSON options, not MVC's,
// so enums need the string converter here too, otherwise "severity" is sent as a number.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<SchedulingDbContext>().Database.MigrateAsync();
}

// The very first start with an empty accounts table: create the admin named in configuration (never overwrites anything).
using (var scope = app.Services.CreateScope())
{
    await AuthSetup.BootstrapAdminAsync(scope.ServiceProvider, app.Logger);
}

app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "same-origin";
    await next();
});
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Development-only: create (or reset) one well-known local test admin. The bootstrap admin above only ever fires when
// the accounts table is completely empty, which does nothing for a local database that already has unrelated accounts
// left over from earlier work — exactly the situation this exists for. Not mapped at all outside Development, so it is
// unreachable wherever it matters: every real deployment fixes ASPNETCORE_ENVIRONMENT=Production (see the Dockerfile),
// so the route simply does not exist there. Hashes the password the same way every other account does
// (IPasswordHasher<AppUser>, the same one AuthController/UsersController use) and never weakens or bypasses sign-in —
// it only ever creates a normal account. The generated password is returned once, in this response body; it is never
// logged and never written to configuration or source.
if (app.Environment.IsDevelopment())
{
    app.MapPost("/api/dev-tools/seed-admin", async (SchedulingDbContext db, IPasswordHasher<AppUser> hasher) =>
    {
        const string email = "dev.admin@localhost";
        var password = AuthSetup.GenerateDevPassword();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null)
        {
            user = new AppUser { Email = email, DisplayName = "Local Dev Admin", PasswordHash = "-", SecurityStamp = AuthSetup.NewStamp() };
            db.Users.Add(user);
        }

        user.IsAdmin = true;
        user.IsActive = true;
        user.PasswordHash = hasher.HashPassword(user, password);
        user.SecurityStamp = AuthSetup.NewStamp();
        await db.SaveChangesAsync();
        return Results.Ok(new { email, password });
    }).AllowAnonymous();
}

app.UseCors();

// Serves the built React app (frontend/dist copied to wwwroot) when deployed as a single site.
// index.html must be revalidated on every load: it names the current hashed bundle, and without an explicit
// Cache-Control a browser caches it heuristically — for hours when the previous build was days old — so a
// rebuilt app keeps showing the old screens. The hashed files under /assets never change and can be kept.
static void SetCacheHeaders(Microsoft.AspNetCore.StaticFiles.StaticFileResponseContext ctx) =>
    ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets")
        ? "public, max-age=31536000, immutable"
        : "no-cache";

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = SetCacheHeaders });

// Everything below needs a signed-in user unless it says otherwise (the fallback authorization policy). The web app's own files
// (page shell, scripts, styles) carry no academic data and are public, so the sign-in page can load; the data is behind the API.
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
// Liveness: answers without touching the database, so a hosting platform can poll it all day without waking or occupying a
// sleeping (scale-to-zero) database. Nothing about the application or its configuration is revealed.
app.MapGet("/healthz", () => Results.Ok("ok")).AllowAnonymous();

// Readiness: can the app reach its database? Only a signed-in admin can ask, so nobody else can wake the database by calling it.
// A failure is logged, and the answer only says "unavailable" (no exception text, host names or connection details).
app.MapGet("/healthz/db", async (SchedulingDbContext db, ILogger<Program> logger, CancellationToken ct) =>
{
    try
    {
        return await db.Database.CanConnectAsync(ct) ? Results.Ok("ok") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        logger.LogError(e, "Database health check failed");
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization(AuthSetup.AdminPolicy);
app.MapFallbackToFile("index.html", new StaticFileOptions { OnPrepareResponse = SetCacheHeaders }).AllowAnonymous();

app.Run();

// Lets the API test project start the real application (WebApplicationFactory<Program>).
public partial class Program;
