namespace DfE.GIAP.Core.Search.Application.Postgres;

public sealed record LearnerSort(LearnerSortField Field, bool Descending)
{
    public static LearnerSort Relevance { get; } = new(LearnerSortField.Relevance, Descending: true);
}

public enum LearnerSortField
{
    Relevance,
    Forename,
    MiddleNames,
    Surname,
    Sex,
    Dob
}
