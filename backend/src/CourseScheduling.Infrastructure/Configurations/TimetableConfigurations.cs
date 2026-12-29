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
            t.HasCheckConstraint("ck_offering_audiences_level", $"level IS NULL OR level BETWEEN {SchedulingRules.NewcomersLevel} AND {SchedulingRules.MaxLevel}");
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

internal sealed class OfferingStaffGroupConfiguration : IEntityTypeConfiguration<OfferingStaffGroup>
{
    public void Configure(EntityTypeBuilder<OfferingStaffGroup> b)
    {
        b.ToTable("offering_staff_groups");
        b.HasKey(x => new { x.OfferingStaffId, x.GroupId });
        b.HasOne(x => x.OfferingStaff).WithMany(s => s.Groups).HasForeignKey(x => x.OfferingStaffId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.GroupId);
    }
}

internal sealed class CourseYearStaffGroupConfiguration : IEntityTypeConfiguration<CourseYearStaffGroup>
{
    public void Configure(EntityTypeBuilder<CourseYearStaffGroup> b)
    {
        b.ToTable("course_year_staff_groups");
        b.HasKey(x => new { x.CourseYearStaffId, x.GroupId });
        b.HasOne(x => x.CourseYearStaff).WithMany(s => s.Groups).HasForeignKey(x => x.CourseYearStaffId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.GroupId);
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
            // Lecture Splitting: only a Lecture can belong to a lecture batch.
            t.HasCheckConstraint("ck_sessions_batch_is_lecture", $"lecture_batch_id IS NULL OR type = '{SessionType.Lecture}'");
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
        // Restrict: a batch that still has sessions can never be deleted by accident; the application detaches or deletes them first, on the user's say-so.
        b.HasOne(x => x.LectureBatch).WithMany(l => l.Sessions).HasForeignKey(x => x.LectureBatchId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.LectureBatchId);
    }
}

internal sealed class LectureSplitPlanConfiguration : IEntityTypeConfiguration<LectureSplitPlan>
{
    public void Configure(EntityTypeBuilder<LectureSplitPlan> b)
    {
        b.ToTable("lecture_split_plans", t =>
            t.HasCheckConstraint("ck_lecture_split_plans_level", $"level BETWEEN {SchedulingRules.NewcomersLevel} AND {SchedulingRules.MaxLevel}"));
        b.Property(x => x.Version).HasDefaultValue(1).IsConcurrencyToken();
        // The plan is part of the offering's setup, so it goes with the offering; sessions keep the offering (and its plan's batches) in place anyway.
        b.HasOne(x => x.Offering).WithMany().HasForeignKey(x => x.OfferingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
        // One plan per course offering, program and level: Business and Business Technology never share one.
        b.HasIndex(x => new { x.OfferingId, x.ProgramId, x.Level }).IsUnique();
    }
}

internal sealed class LectureBatchConfiguration : IEntityTypeConfiguration<LectureBatch>
{
    public void Configure(EntityTypeBuilder<LectureBatch> b)
    {
        b.ToTable("lecture_batches", t => t.HasCheckConstraint("ck_lecture_batches_position", "position >= 1"));
        b.Property(x => x.Label).HasMaxLength(50);
        b.HasOne(x => x.Plan).WithMany(p => p.Batches).HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.PlanId, x.Position }).IsUnique();
        // Lets lecture_batch_groups point at (plan, batch) together, so a membership row can never name a different plan than its batch.
        b.HasAlternateKey(x => new { x.PlanId, x.Id });
    }
}

internal sealed class LectureBatchGroupConfiguration : IEntityTypeConfiguration<LectureBatchGroup>
{
    public void Configure(EntityTypeBuilder<LectureBatchGroup> b)
    {
        b.ToTable("lecture_batch_groups");
        b.HasKey(x => new { x.BatchId, x.GroupId });
        b.HasOne(x => x.Batch).WithMany(l => l.Groups).HasForeignKey(x => new { x.PlanId, x.BatchId }).HasPrincipalKey(l => new { l.PlanId, l.Id }).OnDelete(DeleteBehavior.Cascade);
        // Restrict: a group cannot be deleted while a plan still lists it (the group delete flow removes it from the plan explicitly).
        b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Restrict);
        // Every group belongs to at most one batch of a plan.
        b.HasIndex(x => new { x.PlanId, x.GroupId }).IsUnique();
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
