using CourseScheduling.Domain;

namespace CourseScheduling.Api.Common;

public sealed class SchedulingOptions
{
    public const string SectionName = "Scheduling";

    /// <summary>R-CRS-04: the accepted Course Code format (a regular expression applied after normalisation).</summary>
    public string CourseCodePattern { get; set; } = CourseCodeFormat.DefaultPattern;
}
