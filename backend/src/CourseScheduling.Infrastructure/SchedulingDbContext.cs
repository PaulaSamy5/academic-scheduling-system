using CourseScheduling.Domain.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Infrastructure;

public class SchedulingDbContext(DbContextOptions<SchedulingDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<AcademicProgram> Programs => Set<AcademicProgram>();
    public DbSet<Specialization> Specializations => Set<Specialization>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<StaffMember> Staff => Set<StaffMember>();
    public DbSet<StaffAvailableDay> StaffAvailableDays => Set<StaffAvailableDay>();
    public DbSet<AcademicYear> AcademicYears => Set<AcademicYear>();
    public DbSet<StudentGroup> Groups => Set<StudentGroup>();
    public DbSet<StudentGroupSection> Sections => Set<StudentGroupSection>();
    public DbSet<Term> Terms => Set<Term>();
    public DbSet<CourseOffering> Offerings => Set<CourseOffering>();
    public DbSet<OfferingAudience> OfferingAudiences => Set<OfferingAudience>();
    public DbSet<OfferingStaff> OfferingStaff => Set<OfferingStaff>();
    public DbSet<CourseYearStaff> CourseYearStaff => Set<CourseYearStaff>();
    public DbSet<OfferingStaffGroup> OfferingStaffGroups => Set<OfferingStaffGroup>();
    public DbSet<CourseYearStaffGroup> CourseYearStaffGroups => Set<CourseYearStaffGroup>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SessionGroup> SessionGroups => Set<SessionGroup>();
    public DbSet<SessionStaff> SessionStaff => Set<SessionStaff>();
    public DbSet<LectureSplitPlan> LectureSplitPlans => Set<LectureSplitPlan>();
    public DbSet<LectureBatch> LectureBatches => Set<LectureBatch>();
    public DbSet<LectureBatchGroup> LectureBatchGroups => Set<LectureBatchGroup>();
    public DbSet<InstitutionBranding> Branding => Set<InstitutionBranding>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<PlanDraft> PlanDrafts => Set<PlanDraft>();

    /// <summary>The keys that encrypt sign-in cookies, kept here so sessions survive a restart or redeploy (the host's disk is not durable).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SchedulingDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums are stored as readable text ("Lecture", "Monday", ...).
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }
}
