using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CourseScheduling.Infrastructure.Configurations;

internal sealed class AcademicProgramConfiguration : IEntityTypeConfiguration<AcademicProgram>
{
    public void Configure(EntityTypeBuilder<AcademicProgram> b)
    {
        b.ToTable("programs");
        b.Property(x => x.Name).HasMaxLength(150);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class SpecializationConfiguration : IEntityTypeConfiguration<Specialization>
{
    public void Configure(EntityTypeBuilder<Specialization> b)
    {
        b.Property(x => x.Name).HasMaxLength(150);
        // Existing rows get Level 1 (no restriction) when the column is added; nothing is guessed for them.
        b.Property(x => x.MinimumLevel).HasDefaultValue(SchedulingRules.MinLevel);
        b.ToTable("specializations", t => t.HasCheckConstraint("ck_specializations_minimum_level", $"minimum_level BETWEEN {SchedulingRules.MinLevel} AND {SchedulingRules.MaxLevel}"));
        // Names are unique within a Department (SpecializationsController also checks across its linked copies).
        b.HasIndex(x => new { x.SectionId, x.Name }).IsUnique();
        b.HasOne(x => x.Section).WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Program).WithMany(p => p.Specializations).HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
        // A Specialization may be a sub-specialization/track of another one in the same Program; enforced in
        // ProgramsController (same-Program + no-cycle), since Postgres can't check that cross-row rule declaratively.
        b.HasOne(x => x.Parent).WithMany(x => x.Children).HasForeignKey(x => x.ParentSpecializationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CourseConfiguration : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> b)
    {
        b.Property(x => x.Code).HasMaxLength(32);
        b.Property(x => x.Name).HasMaxLength(200);
        // Existing courses start at the default; no saved session is touched (see SchedulingService.DurationReportAsync).
        b.Property(x => x.LecturePeriods).HasDefaultValue(SchedulingRules.DefaultLecturePeriods);
        // R-CRS-08: the components are a bit mask (Lecture=1, Tutorial=2, Lab=4) and a course always has its Lecture, so the only
        // valid values are 1, 3, 5 and 7. Courses that existed before the column started with all three (7), which is what the
        // system always produced, so no timetable changes until a course is edited.
        b.Property(x => x.Components).HasConversion<int>();   // a bit mask, unlike the other enums, which are stored as names
        b.ToTable("courses", t =>
        {
            t.HasCheckConstraint("ck_courses_lecture_periods", $"lecture_periods BETWEEN 1 AND {SchedulingRules.MaxPeriodsPerSession(TermType.Summer)}");
            t.HasCheckConstraint("ck_courses_components", "components IN (1, 3, 5, 7)");
        });
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> b)
    {
        b.Property(x => x.Code).HasMaxLength(32);
        b.HasIndex(x => x.Code).IsUnique();

        // R-ROOM-01: the confirmed initial rooms. 206, 212 and 213 are intentionally excluded (R-ROOM-05).
        string[] lectureRooms = ["B01", "G01", "101", "201", "301", "103", "104", "105", "203", "204", "205", "209", "210", "211", "303", "304", "305", "309", "310", "311"];
        string[] labRooms = ["G03", "G09", "G12", "B09", "B10", "B11", "B04", "B05", "B03"];
        var id = 1;
        b.HasData(
            lectureRooms.Select(code => new Room { Id = id++, Code = code, Type = RoomType.Lecture, IsActive = true })
                .Concat(labRooms.Select(code => new Room { Id = id++, Code = code, Type = RoomType.Lab, IsActive = true }))
                .ToArray());
    }
}

internal sealed class StaffMemberConfiguration : IEntityTypeConfiguration<StaffMember>
{
    public void Configure(EntityTypeBuilder<StaffMember> b)
    {
        b.ToTable("staff_members");
        b.Property(x => x.Email).HasMaxLength(254);
        b.Property(x => x.FullName).HasMaxLength(200);
        b.Property(x => x.EmploymentType).HasDefaultValue(EmploymentType.FullTime);
        // R-STF-17: NotSet / Provisional / Confirmed; the days themselves are rows in staff_available_days.
        b.Property(x => x.AvailabilityStatus).HasDefaultValue(AvailabilityStatus.NotSet);
        b.HasMany(x => x.AvailableDays).WithOne().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
        // Emails are stored lower-cased by the application, so a plain unique index is case-insensitive in practice.
        b.HasIndex(x => x.Email).IsUnique();
    }
}

internal sealed class StaffAvailableDayConfiguration : IEntityTypeConfiguration<StaffAvailableDay>
{
    public void Configure(EntityTypeBuilder<StaffAvailableDay> b)
    {
        // One row per (person, day): a structured set, never a comma-separated list.
        b.ToTable("staff_available_days", t => t.HasCheckConstraint("ck_staff_available_days_day",
            "day IN ('Saturday', 'Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday')"));
        b.HasKey(x => new { x.StaffMemberId, x.Day });
    }
}

internal sealed class AcademicYearConfiguration : IEntityTypeConfiguration<AcademicYear>
{
    public void Configure(EntityTypeBuilder<AcademicYear> b)
    {
        b.Ignore(x => x.Label);
        b.HasIndex(x => x.StartYear).IsUnique();
        b.ToTable(t => t.HasCheckConstraint("ck_academic_years_start_year", "start_year BETWEEN 2000 AND 2200"));
    }
}

internal sealed class StudentGroupSectionConfiguration : IEntityTypeConfiguration<StudentGroupSection>
{
    public void Configure(EntityTypeBuilder<StudentGroupSection> b)
    {
        b.ToTable("group_sections", t =>
            t.HasCheckConstraint("ck_group_sections_level", $"level BETWEEN {SchedulingRules.NewcomersLevel} AND {SchedulingRules.MaxLevel}"));
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(x => new { x.AcademicYearId, x.ProgramId, x.Level, x.Name }).IsUnique();
    }
}

internal sealed class StudentGroupConfiguration : IEntityTypeConfiguration<StudentGroup>
{
    public void Configure(EntityTypeBuilder<StudentGroup> b)
    {
        b.ToTable("groups", t =>
        {
            t.HasCheckConstraint("ck_groups_level", $"level IS NULL OR level BETWEEN {SchedulingRules.NewcomersLevel} AND {SchedulingRules.MaxLevel}");
            t.HasCheckConstraint("ck_groups_student_count", "student_count IS NULL OR student_count > 0");
            // A Specialization only ever exists inside a Department: enforced together with the one-table-can't-
            // express "no Department at this Program+Level" mutual-exclusivity rule in GroupsController/
            // SectionsController (a Level is either Direct-Groups mode or Department mode, never both).
            t.HasCheckConstraint("ck_groups_specialization_needs_section", "specialization_id IS NULL OR section_id IS NOT NULL");
        });
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasOne(x => x.AcademicYear).WithMany(y => y.Groups).HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Specialization).WithMany().HasForeignKey(x => x.SpecializationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Section).WithMany(s => s.Groups).HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);

        // Two groups with the same name in the same year/program/specialization/level/section would be indistinguishable.
        b.HasIndex(x => new { x.AcademicYearId, x.ProgramId, x.SpecializationId, x.Level, x.SectionId, x.Name })
            .IsUnique()
            .AreNullsDistinct(false);
    }
}

internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.ToTable("app_users");
        b.Property(x => x.Email).HasMaxLength(254);
        b.Property(x => x.DisplayName).HasMaxLength(200);
        b.Property(x => x.PasswordHash).HasMaxLength(512);
        b.Property(x => x.SecurityStamp).HasMaxLength(64);
        b.HasIndex(x => x.Email).IsUnique();
    }
}

internal sealed class DataProtectionKeyConfiguration : IEntityTypeConfiguration<DataProtectionKey>
{
    public void Configure(EntityTypeBuilder<DataProtectionKey> b) => b.ToTable("data_protection_keys");
}
