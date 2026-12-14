# Pupil data

The web app reads pupils' data to build downloads and CTF files, and to work out which datasets the selected pupils
have data in. The data can be read from Cosmos DB or from Postgres. Which one is set by configuration and read at
startup:

```json
"DataSources": {
    "PupilData": "CosmosDb"
}
```

`CosmosDb` is the default. Set `DataSources__PupilData=Postgres` to switch an environment over, and back to `CosmosDb`
to switch back; both need a restart. Reading from Postgres needs the GIAP database, so the web app refuses to start
with `Postgres` in an environment that has none (the legacy App Service). It's independent of `DataSources:Search`
(see [search](search.md)).

## How it's built

The three repositories in `Downloads` (NPD, pupil premium and FE) each have a Cosmos DB and a Postgres implementation.
`Downloads/CompositionRoot.cs` registers one set or the other, so the use cases don't know which source they're reading.

```text
Use case ──> INationalPupilReadOnlyRepository / IPupilPremiumReadOnlyRepository / IFurtherEducationReadOnlyRepository
               ├── CosmosDb…ReadOnlyRepository ──> Cosmos DB document ──> …Dto ──> mapper ──> domain model   (CosmosDb)
               └── Postgres…ReadOnlyRepository                                                                (Postgres)
                     └── PostgresPupilDocuments: pupil + records ──> Cosmos-shaped document ──> …Dto ──> same mapper
```

The [pupil data schema](../AGENTS.md#pupil-data-schema) mirrors the documents the old pipeline writes to Cosmos DB, so
`PostgresPupilDocuments` rebuilds each pupil's document from Postgres: the identifying fields from `npd_pupils`,
`pupil_premium_pupils` or `further_education_learners`, and each dataset's rows (e.g. `KS2`, `Census_Autumn`,
`Pupil_Premium`, `SEN`) from the records' `data`. It's read into the same DTOs with the same Newtonsoft settings as
the Cosmos DB SDK uses, so the DTOs' mappers, and everything after them, are shared.

Pupils are found as in Cosmos DB: NPD and pupil premium pupils by an exact match on UPN, which can give more than one
pupil for a UPN, and FE learners by ULN.

## Differences from Cosmos DB

| | Cosmos DB | Postgres |
|---|---|---|
| Values | The types Spark inferred, e.g. `7` or `1.5` | Strings as in the data file, e.g. `007` or `1.50`. A value read into a number or date field is the same; one read into a string field (most of them) keeps the data file's form, as the [prepared downloads](file-ingestion.md#prepared-downloads) do. |
| `DOB` and `EntryDate` given as `dd/MM/yyyy` in a data file | Read month-first by the old pipeline | Read day-first (see [dates](file-ingestion.md#dates)) |
| A dataset's rows | In the order the old pipeline wrote them | In academic year order, then data file order |
| Empty values | Left out of the document | `null` in `data`; ignored when reading, so a number field is `0` either way |
| Failure | Logged, and no pupils returned | Throws, so the user sees an error rather than an empty download |

Any other difference comes from what the new pipeline writes, which the [verification tool](verification.md) compares
with Cosmos DB.

Still to do before switch-over: compare the downloads and CTF files built from each source for the same pupils, and
load test at realistic concurrency.
