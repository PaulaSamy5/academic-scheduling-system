using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace CourseScheduling.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSchedulingDatabase(this IServiceCollection services, string connectionString) =>
        services.AddDbContext<SchedulingDbContext>(options => Configure(options, connectionString));

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
}

/// <summary>Lets `dotnet ef migrations add` build the model without a running database or secrets.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SchedulingDbContext>
{
    public SchedulingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=course_scheduling;Username=postgres";
        var builder = new DbContextOptionsBuilder<SchedulingDbContext>();
        DependencyInjection.Configure(builder, connectionString);
        return new SchedulingDbContext(builder.Options);
    }
}
