# Pupil search

The web app's six pupil searches (NPD, pupil premium and further education, each by name and by UPN/ULN) can be answered by Azure Search or by Postgres. Which one is set by configuration and read at startup:

```json
"DataSources": {
    "Search": "AzureSearch"
}
```

`AzureSearch` is the default. Set `DataSources__Search=Postgres` to switch an environment over, and back to `AzureSearch` to switch back; both need a restart. Postgres search needs the GIAP database, so the web app refuses to start with `Postgres` in an environment that has none (the legacy App Service).

## How it's built

The use case requests are unchanged, so the controllers don't know which source answers them. They still carry Azure Search's vocabulary: index names, `SurnameLC`/`DOBYear` filters and the `search.score()` sort.

```text
Controller ──> IUseCase<XxxRequest, SearchResponse<XxxLearners>>
                 ├── XxxUseCase ──> search service ──> AzureSearchServiceAdaptor          (AzureSearch)
                 └── PostgresXxxUseCase                                                    (Postgres)
                       ├── SearchRequestTranslator: request ──> LearnerNameSearch / LearnerIdentifierSearch
                       └── ILearnerSearchQuery<XxxLearners> ──> Infrastructure/Postgres/XxxSearchQuery (EF Core)
```

`Search/CompositionRoot.cs` registers one set of use cases or the other. `SearchRequestTranslator` is the only Postgres code that reads the Azure Search vocabulary.

## Matching and ranking

Azure Search ran a simple query with `SearchMode.Any` over `Forename` and `Surname` using the standard analyzer, so a pupil matches if any word of their forename or surname equals any word searched for, ignoring case. Postgres does the same with full-text search. Each pupil table has a stored, GIN-indexed `name_search_vector` column holding `to_tsvector('simple', forename || ' ' || surname)`. The query ORs the searched words, and a word ending in `*` is a prefix search, as in Azure Search.

| | Azure Search | Postgres |
|---|---|---|
| Relevance order | BM25, which favours rarer names | `ts_rank`, which counts matching words but doesn't weight rare ones. Pupils matching more of the words still come first, but the order among the rest can differ. |
| Ties | Arbitrary | By pupil matching ref (ULN for FE), so paging is stable |
| Apostrophes | `O'Brien` is one word | `o` and `brien`; searching `O'Brien` still finds it |
| Query operators | `+ - " ( ) ~` etc. | Ignored; only a trailing `*` is supported |
| Sorting by name | As stored | Ignoring case |
| Identifier search | Case-insensitive | Identifiers are upper-cased, so stored UPNs must be upper case |
| Search failure | Shown as no results | Throws, so the user sees an error |

## Facets and filters

Facets are counted over every match, not only the page returned, and give the 10 most common values, as Azure Search did by default.

In the Azure Search indexes, `ForenameLC`, `MiddlenamesLC` and `SurnameLC` hold each name split into lowercase words. In Postgres they're the stored generated `forename_parts`, `middle_name_parts` and `surname_parts` columns. These are built by `fn_split_names`, which the `AddNameSearchColumns` migration creates. Like the Teaching Record System's function of the same name, it:

- turns curly quotes, backticks and acute accents into apostrophes,
- lowercases the name,
- splits it on runs of spaces and hyphens, and
- drops repeated words, so `Smith-Jones` gives `smith` and `jones`, and `O’Brien` gives `o'brien`.

Unlike TRS, it doesn't remove accents, because Azure's standard analyzer kept them. A name facet counts each learner once per word. A name filter matches a learner who has any of the filter's values among that name's words.

Because the function is `IMMUTABLE` and its results are stored, changing it doesn't recompute the columns. A new version needs a new function name and a migration that switches the columns over to it.

A sex filter matches any of its values. Date of birth filters match a full date, a year or a year and month.

Still to do before switch-over: replay real queries against both sources and compare the results and their order, and load test at realistic concurrency.
