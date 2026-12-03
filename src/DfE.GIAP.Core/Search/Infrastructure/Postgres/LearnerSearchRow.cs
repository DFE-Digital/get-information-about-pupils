using NpgsqlTypes;

namespace DfE.GIAP.Core.Search.Infrastructure.Postgres;

/// <summary>
/// The columns name and identifier searches use, projected from each learner table so they can share one query.
/// </summary>
internal sealed class LearnerSearchRow
{
    /// <summary>The table's primary key, for a stable order between rows that otherwise sort equally.</summary>
    public required string Key { get; init; }

    /// <summary>The UPN or ULN.</summary>
    public required string? Identifier { get; init; }

    public required string? Forename { get; init; }
    public required string? MiddleNames { get; init; }
    public required string? Surname { get; init; }
    public required string? Sex { get; init; }
    public required DateOnly? Dob { get; init; }
    public required int? LaCode { get; init; }
    public required NpgsqlTsVector NameSearchVector { get; init; }

    /// <summary>Each name's lowercase words, as split by <c>fn_split_names</c>.</summary>
    public required string[] ForenameParts { get; init; }

    /// <inheritdoc cref="ForenameParts"/>
    /// <remarks><see langword="null"/> for further education learners, who have no middle names.</remarks>
    public required string[]? MiddleNameParts { get; init; }

    /// <inheritdoc cref="ForenameParts"/>
    public required string[] SurnameParts { get; init; }
}
