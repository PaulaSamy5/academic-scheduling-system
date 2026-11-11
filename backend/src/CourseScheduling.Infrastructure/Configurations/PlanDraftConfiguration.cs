using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CourseScheduling.Infrastructure.Configurations;

internal sealed class PlanDraftConfiguration : IEntityTypeConfiguration<PlanDraft>
{
    public void Configure(EntityTypeBuilder<PlanDraft> b)
    {
        b.ToTable("plan_drafts");
        b.Property(x => x.Name).HasMaxLength(120);
        b.Property(x => x.PayloadJson).HasColumnType("text");
        b.Property(x => x.CreatedBy).HasMaxLength(200);
        b.HasOne(x => x.Term).WithMany().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.TermId, x.UpdatedAtUtc });
    }
}
