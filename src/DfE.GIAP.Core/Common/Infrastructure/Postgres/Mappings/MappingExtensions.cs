using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace DfE.GIAP.Core.Common.Infrastructure.Postgres.Mappings;

internal static class MappingExtensions
{
    public const string NameSearchVectorProperty = "NameSearchVector";
    public const string ForenamePartsProperty = "ForenameParts";
    public const string MiddleNamePartsProperty = "MiddleNameParts";
    public const string SurnamePartsProperty = "SurnameParts";

    // A trigram index supports fuzzy and partial name matching (similarity, LIKE and ILIKE)
    public static IndexBuilder<T> HasTrigramIndex<T>(this EntityTypeBuilder<T> builder, Expression<Func<T, object?>> property)
        where T : class =>
        builder.HasIndex(property).HasMethod("gin").HasOperators("gin_trgm_ops");

    // The columns name search uses, as shadow properties so they stay out of the entity classes:
    // - the words of the forename and surname, to match search terms against. The 'simple' configuration lowercases
    //   words without stemming them, like the standard analyzer on the Azure Search name fields.
    // - each name's words in lower case, for the name facets and filters, like the Azure Search ForenameLC,
    //   MiddlenamesLC and SurnameLC fields. fn_split_names is created by the AddNameSearchColumns migration.
    public static void HasNameSearchColumns<T>(this EntityTypeBuilder<T> builder, bool hasMiddleNames = true)
        where T : class
    {
        builder.Property<NpgsqlTsVector>(NameSearchVectorProperty)
            .HasComputedColumnSql(
                "to_tsvector('simple'::regconfig, coalesce(forename, '') || ' ' || coalesce(surname, ''))",
                stored: true);
        builder.HasIndex(NameSearchVectorProperty).HasMethod("gin");

        builder.HasNameParts(ForenamePartsProperty, "forename");
        builder.HasNameParts(SurnamePartsProperty, "surname");

        if (hasMiddleNames)
        {
            builder.HasNameParts(MiddleNamePartsProperty, "middle_names");
        }
    }

    // Nullable only because EF Core refuses to insert a required collection it leaves for the database to fill;
    // fn_split_names never returns null.
    private static void HasNameParts<T>(this EntityTypeBuilder<T> builder, string property, string column)
        where T : class =>
        builder.Property<string[]>(property)
            .HasComputedColumnSql($"fn_split_names({column})", stored: true);
}
