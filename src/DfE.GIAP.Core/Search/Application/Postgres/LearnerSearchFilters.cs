namespace DfE.GIAP.Core.Search.Application.Postgres;

/// <summary>
/// Each filter is ignored when empty; a learner must match all the others, and any one value within each.
/// </summary>
public sealed record LearnerSearchFilters
{
    public static LearnerSearchFilters None { get; } = new();

    /// <summary>Lowercase whole names.</summary>
    public IReadOnlyList<string> Forenames { get; init; } = [];

    /// <summary>Lowercase whole names.</summary>
    public IReadOnlyList<string> MiddleNames { get; init; } = [];

    /// <summary>Lowercase whole names.</summary>
    public IReadOnlyList<string> Surnames { get; init; } = [];

    /// <summary>Sex codes, e.g. <c>M</c> or <c>F</c>.</summary>
    public IReadOnlyList<string> Sexes { get; init; } = [];

    public DateOnly? Dob { get; init; }

    public int? DobYear { get; init; }

    /// <summary>Only applies with <see cref="DobYear"/>.</summary>
    public int? DobMonth { get; init; }
}
