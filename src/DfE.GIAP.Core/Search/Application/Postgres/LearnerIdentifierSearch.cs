namespace DfE.GIAP.Core.Search.Application.Postgres;

/// <summary>
/// A search for learners by UPN or ULN.
/// </summary>
public sealed record LearnerIdentifierSearch(
    IReadOnlyList<string> Identifiers,
    LearnerSort Sort,
    int Offset,
    int Size);
