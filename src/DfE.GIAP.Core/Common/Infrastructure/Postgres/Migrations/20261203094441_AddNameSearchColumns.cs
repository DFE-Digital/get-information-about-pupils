using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace DfE.GIAP.Core.Common.Infrastructure.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class AddNameSearchColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A name's distinct words in lower case, splitting on spaces and hyphens, like the Azure Search
            // ForenameLC, MiddlenamesLC and SurnameLC fields. Curly quotes, backticks and acute accents become
            // apostrophes. Based on fn_split_names in the Teaching Record System. IMMUTABLE so generated columns can
            // use it; stored values aren't recomputed if it changes, so a new version needs a new function name.
            migrationBuilder.Sql("""
                CREATE FUNCTION fn_split_names(name text) RETURNS text[] AS $$
                    SELECT coalesce(array_agg(DISTINCT part ORDER BY part), '{}')
                    FROM unnest(string_to_array(
                        regexp_replace(
                            lower(translate(coalesce(name, ''), U&'\0060\00B4\2018\2019', U&'\0027\0027\0027\0027')),
                            '(\s|-)+', ' ', 'g'),
                        ' ')) AS part
                    WHERE part <> ''
                $$ LANGUAGE sql IMMUTABLE PARALLEL SAFE;
                """);

            migrationBuilder.AddColumn<string[]>(
                name: "forename_parts",
                table: "pupil_premium_pupils",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(forename)",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "middle_name_parts",
                table: "pupil_premium_pupils",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(middle_names)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "name_search_vector",
                table: "pupil_premium_pupils",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "to_tsvector('simple'::regconfig, coalesce(forename, '') || ' ' || coalesce(surname, ''))",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "surname_parts",
                table: "pupil_premium_pupils",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(surname)",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "forename_parts",
                table: "npd_pupils",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(forename)",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "middle_name_parts",
                table: "npd_pupils",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(middle_names)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "name_search_vector",
                table: "npd_pupils",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "to_tsvector('simple'::regconfig, coalesce(forename, '') || ' ' || coalesce(surname, ''))",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "surname_parts",
                table: "npd_pupils",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(surname)",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "forename_parts",
                table: "further_education_learners",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(forename)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "name_search_vector",
                table: "further_education_learners",
                type: "tsvector",
                nullable: true,
                computedColumnSql: "to_tsvector('simple'::regconfig, coalesce(forename, '') || ' ' || coalesce(surname, ''))",
                stored: true);

            migrationBuilder.AddColumn<string[]>(
                name: "surname_parts",
                table: "further_education_learners",
                type: "text[]",
                nullable: true,
                computedColumnSql: "fn_split_names(surname)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_pupil_premium_pupils_name_search_vector",
                table: "pupil_premium_pupils",
                column: "name_search_vector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_npd_pupils_name_search_vector",
                table: "npd_pupils",
                column: "name_search_vector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_further_education_learners_name_search_vector",
                table: "further_education_learners",
                column: "name_search_vector")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pupil_premium_pupils_name_search_vector",
                table: "pupil_premium_pupils");

            migrationBuilder.DropIndex(
                name: "ix_npd_pupils_name_search_vector",
                table: "npd_pupils");

            migrationBuilder.DropIndex(
                name: "ix_further_education_learners_name_search_vector",
                table: "further_education_learners");

            migrationBuilder.DropColumn(
                name: "forename_parts",
                table: "pupil_premium_pupils");

            migrationBuilder.DropColumn(
                name: "middle_name_parts",
                table: "pupil_premium_pupils");

            migrationBuilder.DropColumn(
                name: "name_search_vector",
                table: "pupil_premium_pupils");

            migrationBuilder.DropColumn(
                name: "surname_parts",
                table: "pupil_premium_pupils");

            migrationBuilder.DropColumn(
                name: "forename_parts",
                table: "npd_pupils");

            migrationBuilder.DropColumn(
                name: "middle_name_parts",
                table: "npd_pupils");

            migrationBuilder.DropColumn(
                name: "name_search_vector",
                table: "npd_pupils");

            migrationBuilder.DropColumn(
                name: "surname_parts",
                table: "npd_pupils");

            migrationBuilder.DropColumn(
                name: "forename_parts",
                table: "further_education_learners");

            migrationBuilder.DropColumn(
                name: "name_search_vector",
                table: "further_education_learners");

            migrationBuilder.DropColumn(
                name: "surname_parts",
                table: "further_education_learners");

            migrationBuilder.Sql("DROP FUNCTION fn_split_names(text);");
        }
    }
}
