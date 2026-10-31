using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CourseScheduling.Infrastructure.Configurations;

internal sealed class TermConfiguration : IEntityTypeConfiguration<Term>
{
    public void Configure(EntityTypeBuilder<Term> b)
    {
        b.HasOne(x => x.AcademicYear).WithMany(y => y.Terms).HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AcademicYearId, x.Type }).IsUnique();
    }
}

internal sealed class CourseOfferingConfiguration : IEntityTypeConfiguration<CourseOffering>
{
    public void Configure(EntityTypeBuilder<CourseOffering> b)
    {
        b.ToTable("course_offerings");
        b.HasOne(x => x.Term).WithMany(t => t.Offerings).HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TermId, x.CourseId }).IsUnique();
    }
}

internal sealed class OfferingAudienceConfiguration : IEntityTypeConfiguration<OfferingAudience>
{
    public void Configure(EntityTypeBuilder<OfferingAudience> b)
    {
        b.ToTable("offering_audiences", t =>
        {
            t.HasCheckConstraint("ck_offering_audiences_level", $"level IS NULL OR level BETWEEN {SchedulingRules.MinLevel} AND {SchedulingRules.MaxLevel}");
            // A null program means "common to every Program at this Level" (R-ACAD-09): Level is then required,
            // and a specialization or department (which always belong to one Program) cannot be set.
            t.HasCheckConstraint("ck_offering_audiences_common_requires_level", "program_id IS NOT NULL OR level IS NOT NULL");
            t.HasCheckConstraint("ck_offering_audiences_common_no_specialization", "program_id IS NOT NULL OR specialization_id IS NULL");
            t.HasCheckConstraint("ck_offering_audiences_common_no_section", "program_id IS NOT NULL OR section_id IS NULL");
        });
        b.HasOne(x => x.Offering).WithMany(o => o.Audiences).HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Specialization).WithMany().HasForeignKey(x => x.SpecializationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Section).WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.OfferingId, x.ProgramId, x.SpecializationId, x.SectionId, x.Level }).IsUnique().AreNullsDistinct(false);
    }
}

internal sealed class OfferingStaffConfiguration : IEntityTypeConfiguration<OfferingStaff>
{
    public void Configure(EntityTypeBuilder<OfferingStaff> b)
    {
        b.Property(x => x.Components).HasConversion<int>();   // a bit mask (Lecture 1, Tutorial 2, Lab 4), like Course.Components
        b.ToTable("offering_staff", t =>
        {
            t.HasCheckConstraint("ck_offering_staff_primary_is_doctor", $"NOT is_primary_doctor OR role_at_assignment = '{StaffRole.Doctor}'");
            // R-STF-18: a Doctor covers exactly the Lecture; a TA covers Tutorial, Lab or both (2, 4, 6), never the Lecture, never nothing.
            t.HasCheckConstraint("ck_offering_staff_components", $"(role_at_assignment = '{StaffRole.Doctor}' AND components = 1) OR (role_at_assignment = '{StaffRole.TeachingAssistant}' AND components IN (2, 4, 6))");
        });
        b.HasOne(x => x.Offering).WithMany(o => o.Staff).HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.StaffMember).WithMany().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.OfferingId, x.StaffMemberId }).IsUnique();

        // R-STF-09: at most one Primary Doctor per offering.
        b.HasIndex(x => x.OfferingId).IsUnique().HasFilter("is_primary_doctor").HasDatabaseName("ux_offering_staff_one_primary_doctor");
    }
}

/// <summary>The yearly staff of a catalogue course (R-STF-18): defaults for that year's offerings, kept apart per academic year.</summary>
internal sealed class CourseYearStaffConfiguration : IEntityTypeConfiguration<CourseYearStaff>
{
    public void Configure(EntityTypeBuilder<CourseYearStaff> b)
    {
        b.Property(x => x.Components).HasConversion<int>();
        b.ToTable("course_year_staff", t =>
        {
            t.HasCheckConstraint("ck_course_year_staff_primary_is_doctor", $"NOT is_primary_doctor OR role_at_assignment = '{StaffRole.Doctor}'");
            t.HasCheckConstraint("ck_course_year_staff_components", $"(role_at_assignment = '{StaffRole.Doctor}' AND components = 1) OR (role_at_assignment = '{StaffRole.TeachingAssistant}' AND components IN (2, 4, 6))");
        });
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.StaffMember).WithMany().HasForeignKey(x => x.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.CourseId, x.AcademicYearId, x.StaffMemberId }).IsUnique();
        b.HasIndex(x => x.AcademicYearId);

        // At most one Primary Doctor per course per year (as R-STF-09 does for an offering).
        b.HasIndex(x => new { x.CourseId, x.AcademicYearId }).IsUnique().HasFilter("is_primary_doctor").HasDatabaseName("ux_course_year_staff_one_primary_doctor");
    }
}

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> b)
    {
        b.ToTable("sessions", t =>
        {
            t.HasCheckConstraint("ck_sessions_start_period", $"start_period BETWEEN 1 AND {SchedulingRules.PeriodsPerDay}");
            t.HasCheckConstraint("ck_sessions_period_count", "period_count >= 1");
            t.HasCheckConstraint("ck_sessions_within_day", $"start_period + period_count - 1 <= {SchedulingRules.PeriodsPerDay}");
            // R-SES-09 / A3: online => no room. R-ROOM-07/08: an in-person session has a room, unless its room is explicitly TBA
            // (then it has none, and no placeholder room record exists); a provisional room is stored but flagged for review.
            t.HasCheckConstraint("ck_sessions_online_room",
                "(is_online AND room_id IS NULL AND room_status = 'Confirmed') " +
                "OR (NOT is_online AND room_id IS NOT NULL AND room_status IN ('Confirmed', 'NeedsReview')) " +
                "OR (NOT is_online AND room_id IS NULL AND room_status = 'Tba')");
        });
        b.Property(x => x.RoomStatus).HasDefaultValue(RoomAssignment.Confirmed);
        b.Property(x => x.SplitLabel).HasMaxLength(50);
        b.HasOne(x => x.Offering).WithMany(o => o.Sessions).HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Term>().WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TermId, x.Day });
    }
}

internal sealed class SessionGroupConfiguration : IEntityTypeConfiguration<SessionGroup>
{
    public void Configure(EntityTypeBuilder<SessionGroup> b)
    {
        b.ToTable("session_groups", t =>
        {
            t.HasCheckConstraint("ck_session_groups_part_count", "part_student_count IS NULL OR part_student_count > 0");
            t.HasCheckConstraint("ck_session_groups_whole_has_no_count", $"participation = '{Participation.Part}' OR part_student_count IS NULL");
        });
        b.HasKey(x => new { x.SessionId, x.GroupId });
        b.HasOne(x => x.Session).WithMany(s => s.Groups).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SessionStaffConfiguration : IEntityTypeConfiguration<SessionStaff>
{
    public void Configure(EntityTypeBuilder<SessionStaff> b)
    {
        b.ToTable("session_staff");
        b.HasKey(x => new { x.SessionId, x.OfferingStaffId });
        b.HasOne(x => x.Session).WithMany(s => s.Staff).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        // Restrict: staff cannot be removed from an offering while still on its sessions (A12).
        b.HasOne(x => x.OfferingStaff).WithMany().HasForeignKey(x => x.OfferingStaffId).OnDelete(DeleteBehavior.Restrict);
    }
}
