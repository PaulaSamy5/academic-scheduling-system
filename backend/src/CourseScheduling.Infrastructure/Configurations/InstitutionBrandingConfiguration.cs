using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CourseScheduling.Infrastructure.Configurations;

internal sealed class InstitutionBrandingConfiguration : IEntityTypeConfiguration<InstitutionBranding>
{
    public void Configure(EntityTypeBuilder<InstitutionBranding> b)
    {
        b.ToTable("institution_branding", t => t.HasCheckConstraint("ck_institution_branding_single_row", "id = 1"));
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.UniversityName).HasMaxLength(200);
        b.Property(x => x.FacultyName).HasMaxLength(200);
        b.Property(x => x.UniversityLogoType).HasMaxLength(32);
        b.Property(x => x.FacultyLogoType).HasMaxLength(32);
    }
}
