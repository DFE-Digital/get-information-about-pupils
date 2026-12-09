# Verification

We only switch over to the new data pipeline once what it writes has been proven to match what the old pipeline
writes. The verification tool (`src/DfE.GIAP.Verification`) compares the two and reports every difference, so each one
can be fixed or explained and accepted.

It's a console app shipped in the Docker image as `/apps/verify`. It's run in the Worker pod, which can already reach
Postgres and has the configuration it needs.

Verification is done by hand, in two places:

1. [In test](#verifying-in-test), with anonymised copies of production's data files. The old pipeline is run over them
   once; the new pipeline is then replayed over them after every fix, and compared with what the old one wrote. This
   finds most differences early.
2. [In production](#verifying-in-production), with the real files, against what the old pipeline really wrote. This
   is the gate for the switch-over.

## What's compared

What the new pipeline wrote is the "new" side and what the old pipeline wrote is the "old" side.

| Check | New | Old |
| --- | --- | --- |
| `records` | `npd_pupils` and `npd_pupil_records` | Cosmos DB `pupil-noskill` |
| | `pupil_premium_pupils` | Cosmos DB `pupil-premium-v2` |
| | `further_education_learners` and `further_education_learner_records` | Cosmos DB `further-education-v2` |
| `data-files` | Each data file's latest `ingest_runs` row | The document the old pipeline writes to the Cosmos DB `reference` container for each data file |
| | `ingest_rejected_rows` | `giap_exceptions_<run ID>.csv` in `<folder>/report/` of the `giapdataprocessing` container |
| `downloads` | The `downloads` container | The `giapdownloads` container |

GIAS reference data isn't compared.

### Records

Each pupil (by `PupilMatchingRef`) or learner (by `ULN`) is compared in both directions: whether it's on each side,
every field of it, and every value of every row of every dataset. The fields and datasets are named as the old
pipeline names them, e.g. `Surname` and `KS2`. Cosmos DB's own fields (`id` and those starting `_`) aren't compared.

A dataset's rows are compared as a multiset. Rows that match are paired first; the rows left over are paired with the
row they have the most values in common with, so a wrong value is reported as that value rather than as a missing row.
Rows in a different order are reported separately, as `row-order`.

### Values

The new pipeline keeps values as the strings in the data file, but the old pipeline wrote the types Spark inferred. So a
value is either equal, equivalent or different:

- **Equivalent**: the values only differ in their type, e.g. `"007"` and `7` (`number-equivalent`), `"true"` and
  `true` (`boolean-equivalent`), or `"2010-03-01"` and `"2010-03-01T00:00:00.000Z"` (`date-equivalent`). Slashed dates
  are read day-first, so a date Spark read month-first is different, not equivalent.
- **Different** (`value-different`): anything else.

A missing field and a `null` are the same. A field that's only on one side is `field-missing-in-new` or
`field-missing-in-old`.

### Data files

For each data file, the latest result on each side is compared: whether it succeeded (the old pipeline only writes a
`reference` document for a data file that succeeded) and, if both succeeded, the counts of source rows, rejected rows,
rows that passed and unique records (`records_written` on the new side). Children looked after files aren't compared, as
the old pipeline only split them into prepared downloads.

The rejected rows are compared as a multiset, by their values; the reasons aren't compared, as the pipelines word them
differently. The old pipeline's file doesn't have the row numbers. It's found from the old pipeline's run ID, if it's
given with `--legacy-run-id`, or else as the only file in the folder last modified while the data file was being
processed, according to its `reference` document. If neither finds it, the data file's rejected rows are reported as
`not-compared`.

### Prepared downloads

Each file is compared by path: whether it's on each side, its BOM, encoding and line endings, its header, and its rows
as a multiset.

With `--scope keys`, a file is compared if either:

- it has one of the names the zips' data files are written to, e.g. `LA/<LA>/pp2425_<LA>_1.csv` for
  `NPD_pupil-premium_2425_U.txt`, whenever either side wrote it. So a file only the old pipeline wrote is still found
  when the new pipeline has been replayed since.
- it has changed on either side since the first zip was uploaded. This finds files whose names aren't known, such as a
  kind of file only the old pipeline writes.

## Running it

```sh
kubectl exec -n <namespace> deploy/<worker deployment> -- \
  dotnet /apps/verify/DfE.GIAP.Verification.dll compare --scope keys --file ks2/NPD_KS2_2025_U.zip
```

| Option | |
| --- | --- |
| `--scope keys` | Only compare what's in the zips given with `--file`: the pupils and learners in their data files (including rows that were rejected), their data files, and their prepared downloads (see [Prepared downloads](#prepared-downloads)). Use this in test, where there's other data. |
| `--scope full` | Compare everything on both sides. |
| `--file <path>` | A zip, as its path in `ingest_files`, e.g. `ks2/NPD_KS2_2025_U.zip`. Can be repeated. |
| `--legacy-run-id <data file name>=<run ID>` | The old pipeline's Data Factory run ID for a data file, to find its rejected rows. Can be repeated. |
| `--check records\|data-files\|downloads` | Only run these checks. Can be repeated. |
| `--detail` | Also write every difference, with its values, to `details.csv`. |
| `--batch-size`, `--concurrency` | How many records to read at a time (default 250), and how many batches at once (default 2). |
| `--max-ru <n>` | The most Cosmos DB request units to use a second. Set this in production, and run out of hours, so the web app keeps the throughput it needs. Throttled requests are also retried for as long as Cosmos DB says to wait. |
| `--output <folder>` | Also write the report to a local folder. |
| `--rules <path>` | Use a different accepted differences file. |

It exits with `0` if there are no differences that haven't been accepted, `1` if there are, and `2` if it couldn't run.

### A zip's status in the new pipeline

After uploading a zip, poll `ingest-status` until the new pipeline has finished with it:

```sh
kubectl exec -n <namespace> deploy/<worker deployment> -- \
  dotnet /apps/verify/DfE.GIAP.Verification.dll ingest-status --file ks2/NPD_KS2_2025_U.zip
```

It writes the zip's row in `ingest_files` as JSON, with `status` one of `Pending`, `Processing`, `Succeeded` or
`Failed`, or `NotFound` if the new pipeline hasn't found the zip yet:

```json
{"path":"ks2/NPD_KS2_2025_U.zip","status":"Succeeded","error":null,"attempts":1,"firstSeenAt":"2026-12-03T09:00:00Z","lastProcessedAt":"2026-12-03T09:01:00Z"}
```

It exits with `0` unless it couldn't run, when it exits with `2`.

### Resetting the new pipeline in test

Before the manifest's zips are replayed through the new pipeline, `reset` deletes what it holds for them, so a replay
starts from the same state every time, whatever junk or earlier replays left. The old pipeline isn't reset: it's only
run over the zips once (see [Verifying in test](#verifying-in-test)).

```sh
kubectl exec -n <namespace> deploy/<worker deployment> -- \
  dotnet /apps/verify/DfE.GIAP.Verification.dll reset --dry-run
```

It reads `files/manifest.json` and `files/collisions.json` from the `verification` container, and deletes:

- every NPD pupil with a record in a dataset and academic year of the manifest's data files, or whose PMR is in
  `collisions.json`, with all their records. Pupils who only have records in other datasets and years are kept.
- every pupil premium pupil and FE learner, with their records, as the old pipeline wipes those on every run.
- the manifest zips' `ingest_files`, `ingest_runs` and `ingest_rejected_rows`, then every copy of the zips in the
  `ingest` container's `upload/`, `processed/` and `error/` folders.
- everything in the `downloads` container.

The datasets and years come from the names of the data files in the zips, not the zips' names. The database is reset in
one transaction, before the blobs; if it fails part way, running it again finishes the job. It prints a table of what
it deleted, or with `--dry-run`, what it would delete, without deleting anything.

It refuses to run, exiting with `2`, unless `Verification:AllowReset` is `true`, which is only set in the test
environment (`terraform/application/config/test.yml`). It also refuses if there's no `collisions.json` (run
`check-collisions` first), or if the new pipeline is busy: a zip is waiting in an `upload/` folder, or is `Pending` or
`Processing` in `ingest_files`.

## Configuration

The tool reads the same configuration as the Worker, plus:

| Key | |
| --- | --- |
| `RepositoryOptions:EndpointUri`, `RepositoryOptions:PrimaryKey` | The Cosmos DB account, as for the web app. The database and container names are in the tool's `appsettings.json`. |
| `BlobStorageOptions` | The old downloads storage account, as for the web app. Locally, `Verification:LegacyDownloadsStorage` can be a connection string instead, e.g. for Azurite. |
| `Verification:LegacyProcessingStorage` | A SAS URL with read and list permissions for the old pipeline's `giapdataprocessing` container. Locally, it can be a connection string. |
| `Verification:AllowReset` | `true` to let `reset` run. Only set in the test environment. |

The old storage accounts aren't managed by Terraform, so `Verification--LegacyProcessingStorage` is added to the `app`
Key Vault by hand, in test and production only. It reaches the Worker pod on its next deploy.

## The report

The report is written to the `verification` container of the ingest storage account, in `reports/<time>/`:

- `summary.md`: the differences grouped by comparison, dataset, field and kind, with a count and up to 20 example keys
  for each, and how many records, data files, rejected rows and files were compared. It's also written to standard
  output.
- `summary.json`: the same, as JSON.
- `details.csv`: every difference with its values, with `--detail`.

The summary has no values, only keys, so it's safe to share, e.g. on an issue. `details.csv` has values,
which in production are personal data; it stays in the production storage account.

## Accepting differences

A difference that's been explained is accepted with a rule in `src/DfE.GIAP.Verification/accepted-differences.json`.
Accepted differences are still in the report, with the reason, but don't fail the comparison.

```json
{
    "kind": "number-equivalent",
    "comparison": "downloads",
    "dataset": "*",
    "field": "UPN",
    "newValue": "\"0\\d+\"",
    "reason": "Values aren't converted to the types Spark inferred, e.g. a value with leading zeros keeps them.",
    "docs": "docs/file-ingestion.md#prepared-downloads"
}
```

`kind`, `reason` and `docs` are required. `comparison`, `dataset` and `field` can be omitted or `*` to match anything.
`newValue` and `oldValue` are regular expressions the whole value, as JSON, must match. Every accepted difference must
be documented, with `docs` linking to where; for a deliberate difference from the old pipeline, that's the
[file ingestion](file-ingestion.md) docs.

The comparisons are `pupil-noskill`, `pupil-premium`, `further-education`, `file-results`, `rejected-rows` and
`downloads`. The kinds are listed in `DifferenceKinds`.

## Anonymising production files

Verification starts in the test environment, by running both pipelines over production's data files. Test can't have
personal data, so the files are anonymised first with the tool's `anonymise` command. It reads the zips the
old pipeline kept in its production `giapdataprocessing` container (`<folder>/raw/` and `<folder>/processed/`) and
writes anonymised copies to the `files/` folder of the test environment's `verification` container, with the same zip
and data file names.

It's run by a named person, on a DfE-managed device, with their own Azure CLI login. The real files are streamed from
production into the anonymised zips in memory and are never written to disk. A zip isn't committed to the `verification`
container until it's finished, so an interrupted run leaves nothing behind.

### Access

With `--key-vault`, the tool reads three secrets from the production `app` Key Vault (`s189p01-giap-pd-app-kv`), which
needs the Key Vault Secrets User role, activated through PIM. They're only held in memory.

| Secret | |
| --- | --- |
| `Verification--LegacyProcessingStorage` | The read and list SAS for `giapdataprocessing` that `compare` already uses. |
| `Verification--AnonymisedFilesStorage` | A SAS URL for the test environment's `verification` container (`s189t01giaptsingestsa`), with create, write and list permissions only (list shows only blob names, to skip zips that are already there). Added by hand. |
| `Verification--AnonymisationKey` | 32 random bytes, base64-encoded, e.g. from `openssl rand -base64 32`. Added by hand, and only ever in production. |

The tool refuses to write anywhere but a `verification` container in another storage account that isn't production's.
Without `--key-vault` it reads the three from configuration (e.g. User Secrets), but only if both storage accounts are
Azurite, so a key outside the Key Vault can't be used with real files.

Every fake value is derived from the key, so changing it changes every fake identifier, name and DOB. Regenerate all of
the files with `--overwrite` if it ever changes.

### Steps

1. List the zips to choose from. Only their names, sizes and dates are listed.

   ```sh
   dotnet run --project src/DfE.GIAP.Verification -- list-sources --key-vault s189p01-giap-pd-app-kv
   ```

2. Write the manifest: the zips to verify with, in the order they're to be uploaded, and their ingest file paths.

   ```json
   {
       "files": [
           { "source": "ks2/processed/NPD_KS2_2025_U.zip", "target": "ks2/NPD_KS2_2025_U.zip" },
           { "source": "cla/ks2/processed/GIAP_CLA_KS2_2025.zip", "target": "cla-ks2/GIAP_CLA_KS2_2025.zip" }
       ]
   }
   ```

3. Describe the zips' data files, to classify their columns. This lists each data file's columns, how each is
   classified, and for each identifier column the shapes of its values (e.g. `A999999999999`) and how many start with
   each character. It has no values.

   ```sh
   dotnet run --project src/DfE.GIAP.Verification -- anonymise --manifest <manifest> --list-columns --key-vault s189p01-giap-pd-app-kv
   ```

4. Classify every column in `src/DfE.GIAP.Verification/anonymisation.json` (see below), and choose the reserved ranges
   for PMRs from the shapes.

5. Anonymise them. A zip that's already in the `verification` container is skipped, unless `--overwrite` is given, so
   an interrupted run can be resumed by running it again. (If the SAS can't list the container, that's only found out
   once the zip has been anonymised, and it's left as it is.) The manifest is written to `files/manifest.json`, which
   `reset` reads.

   ```sh
   dotnet run --project src/DfE.GIAP.Verification -- anonymise --manifest <manifest> --key-vault s189p01-giap-pd-app-kv
   ```

6. In the test environment's Worker pod, before the files are first replayed, find the fake keys that are already in
   test. Fake ULNs can't have a reserved range (see below), so a few will match the junk already in test. The keys are
   written to `files/collisions.json`, and `reset` deletes those pupils and learners from the new side before every
   replay.

   ```sh
   kubectl exec -n <namespace> deploy/<worker deployment> -- dotnet /apps/verify/DfE.GIAP.Verification.dll check-collisions
   ```

### The classification

`anonymisation.json` classifies every column of every folder's data files. A data file with a column that isn't
classified isn't anonymised, and the run stops, naming the column; so personal data in a column nobody has looked at
can't reach test.

```json
{
    "identifiers": {
        "pmr": [{ "source": "[0-9A-F]{18}", "target": "[G-V][0-9A-F]{17}" }]
    },
    "folders": {
        "ks2": {
            "subject": "PupilMatchingRef",
            "sex": "GENDER",
            "transform": { "PupilMatchingRef": "pmr", "UPN": "upn", "SURNAME": "surname", "FORENAMES": "forename", "DOB": "dob" },
            "keep": ["ACADYR", "GENDER", "LA", "ESTAB", "URN"]
        }
    }
}
```

Column names are matched case-insensitively. `subject` is the PMR or ULN column: a pupil's fake names and DOB are chosen
from their real identifier, so they're the same in every file. `sex` is used to choose fake forenames; it can be a list,
e.g. `["GENDER", "SEX"]`, as a dataset's files name it differently from year to year, and a file's first one is used.
`codes` lists kept columns whose values come from a fixed list of codes that a real name can match, e.g. `CensusTerm`
(a pupil called Autumn in the autumn census); they aren't part of the last check below. Only add a column whose values
you know are codes.

| Transform | |
| --- | --- |
| `keep` | Left as it is. |
| `pmr` | Permuted into the reserved range for its format (see below). A PMR in none of the formats stops the run. |
| `upn` | Permuted into another UPN with a valid check letter; a temporary UPN stays temporary. |
| `uln` | Permuted into another valid ULN. |
| `candidate-number` | Permuted into another number of the same length. |
| `guid` | Permuted into another GUID, keeping its case and hyphens. |
| `forename`, `middle-names`, `surname` | Each word is replaced with a name from `Anonymisation/Names` (the English names from the Bogus library), keeping the case and the spaces and hyphens between them. Never the real name, nor another of the row's real names or identifiers, e.g. a surname is never the pupil's real forename. |
| `dob` | Moved to another day in the same month and year, in the same format. |
| `postcode` | Cut to its outward code, e.g. `SW1A 1AA` to `SW1A`; anything that isn't a postcode is blanked. |
| `address`, `blank` | Blanked. |

Empty values and `NULL` are left as they are. A UPN, ULN, candidate number or GUID that isn't valid is replaced with
characters of the same kinds (a digit for a digit, a letter for a letter), and never gets a valid check character, so
a row the pipelines reject for it is still rejected. A DOB that isn't a date is left as it is, for the same reason.
Days 1 to 12 of a DOB stay in 1 to 12, and later days stay after 12, because the old pipeline read slashed dates
month-first: a date it could read stays one it can read.

Only the bytes of the values that are replaced change. The BOM, quoting, line endings, every other column, and
everything else in the zip, such as metadata documents, are copied exactly. As a last check, a row that would still
have a real identifier or name in any of its columns stops the run; the error names the columns, not the value.
Candidate numbers aren't part of that check, and neither is a value with fewer letters and digits than a ULN and fewer
than two letters, such as an invalid UPN of `0`, a forename that's only an initial, or a surname of `----------`: a
fake value or a code, such as a score or a sex of `F`, often matches one of them by chance, and a name with no letters
is left as it is.

### Fake identifiers

Identifiers are permuted with a keyed format-preserving permutation (a Feistel network with HMAC-SHA256), so two real
identifiers never get the same fake one, and the same identifier gets the same fake one in every file and year.

Fake PMRs are in a reserved range, so they can't be the same as a PMR already in test: each PMR format has a target
format with at least as many values that no real PMR can match, e.g. hex PMRs starting with `G` to `V`. The tool
refuses a classification where a target range is smaller than its format, or overlaps any real format or another
target.

Fake ULNs can't be in a reserved range. A ULN is 9 digits and a check digit, and real ULNs start with every digit
from 1 to 9, so there's no range left with room for them all. They're permuted among all the valid ULNs instead, and
the few that match learners already in test are found by `check-collisions`. UPNs don't need a reserved range: they
aren't a key in either pipeline.

## Verifying in test

The old pipeline's output for a data file doesn't change, so it's run over the anonymised zips once, and what it wrote
is kept as the baseline. Only the new pipeline is reset and replayed, after each fix. The old pipeline is never reset.

In the commands below, `verify` is short for:

```sh
kubectl exec -n <namespace> deploy/<worker deployment> -- dotnet /apps/verify/DfE.GIAP.Verification.dll
```

### Before the first pass

1. [Anonymise the zips](#anonymising-production-files), down to `check-collisions`.
2. Take out of the comparison any zip the old pipeline's current version can't process, such as an NPD file from before
   2024 with a gender column instead of a sex column (see [file ingestion](file-ingestion.md#reading-the-file)). Its
   old side would only ever be "failed", which says nothing about the files to come. These zips are still run through
   the new pipeline [locally](../scripts/ingest-test-data/README.md).
3. Check the manifest has an FE pupil premium zip before any FE SEN zip. The old pipeline empties
   `further-education-v2` before an FE pupil premium file, which removes the junk learners whose ULNs
   `collisions.json` lists. If `collisions.json` lists any PMRs, differences for those pupils are junk, not the
   pipeline's.
4. Reset the new side:

   ```sh
   verify reset --dry-run
   verify reset
   ```

### The first pass: both pipelines

For each zip in the manifest, in order, one at a time:

1. Copy it from `files/<target>` in the `verification` container to both pipelines' upload folders. For the target
   `ks2/NPD_KS2_2025_U.zip`:

   ```sh
   # The new pipeline
   az storage blob copy start --auth-mode login --account-name s189t01giaptsingestsa \
     --source-container verification --source-blob files/ks2/NPD_KS2_2025_U.zip \
     --destination-container ingest --destination-blob ks2/upload/NPD_KS2_2025_U.zip

   # The old pipeline: download it, then upload it to giapdataprocessing in test's old processing storage account
   az storage blob download --auth-mode login --account-name s189t01giaptsingestsa \
     --container-name verification --name files/ks2/NPD_KS2_2025_U.zip --file NPD_KS2_2025_U.zip
   az storage blob upload --auth-mode login --account-name <old processing account> \
     --container-name giapdataprocessing --name ks2/upload/NPD_KS2_2025_U.zip --file NPD_KS2_2025_U.zip
   ```

   The old pipeline's folders for children looked after zips are `cla/ks2` and `cla/ks4`, not `cla-ks2` and `cla-ks4`.

2. Wait for the new pipeline, until the status is `Succeeded` or `Failed`:

   ```sh
   verify ingest-status --file ks2/NPD_KS2_2025_U.zip
   ```

3. Wait for the old pipeline, in the test Data Factory's Monitor, until every pipeline run started since the upload has
   finished. For census and pupil premium zips, the split pipelines that write the prepared downloads
   (`giapCensusPupilSplit`, `giapPupilPremiumSplit`) only start once the main run has finished, so check again after
   it has. Note the main run's ID.

4. Compare, for every zip uploaded so far:

   ```sh
   verify compare --scope keys --detail \
     --file ks2/NPD_KS2_2025_U.zip \
     --legacy-run-id NPD_KS2_2025_U.txt=<run ID>
   ```

5. Record the zip, both sides' results, the run ID and the report's folder on the issue. For each difference: fix the
   new pipeline, or [document and accept it](#accepting-differences). A fix doesn't have to go in before the next zip.

Don't merge to `main` part way through a zip: that deploys to test, and restarts the Worker.

### Later passes: the new pipeline only

After a fix has been deployed to test:

1. `verify reset`.
2. Copy each zip to the `ingest` container only, in the manifest's order, waiting for each with `ingest-status` before
   the next.
3. Compare all of them at once, with the run IDs from the first pass:

   ```sh
   verify compare --scope keys --detail \
     --file ks2/NPD_KS2_2025_U.zip --file ks2/NPD_KS2_2025_A.zip ... \
     --legacy-run-id NPD_KS2_2025_U.txt=<run ID> ...
   ```

Test is clean when this reports no differences that haven't been accepted.

A later pass only compares the state after the last zip, not the state after each one. Where a zip replaced an earlier
one's data (a more mature file for the same dataset and year, or a later pupil premium file), the old side has only the
later one's.

### If the baseline is disturbed

The baseline is no good once anything else has been through the old pipeline in test (e.g. someone uploads a pupil
premium file, which replaces every pupil premium pupil), or once the anonymised zips have been regenerated. Run the
first pass again for the datasets it affects. The old pipeline refuses a less mature file than the one it has stored,
so to run a `U` → `A` → `F` sequence through it again, the stored data for that dataset and year has to be deleted
from it by hand first.

## Verifying in production

> [!WARNING]
> This can't be done yet. It needs the Worker and Postgres in production, and the copy of Cosmos DB's pupil data into
> Postgres.

Production's Cosmos DB holds what the old pipeline really wrote for the real files, so it's what Postgres has to match
at the switch-over. Nothing is anonymised and neither side has junk, so there's less to explain away than in test.

It's run by a named person, out of hours. Every `compare` has `--max-ru`, so the web app keeps the throughput it needs.
`details.csv` has personal data, and stays in the production storage account.

1. **After the copy from Cosmos DB, compare everything.**

   ```sh
   verify compare --scope full --max-ru <n>
   ```

2. **Replay the latest zip of each dataset through the new pipeline.** Postgres already holds the zip's data from the
   copy, so processing it again should change nothing, and any difference is the new pipeline's.

   - Choose, for each dataset, the last zip the old pipeline processed. Its output is the only one still in Cosmos DB;
     an earlier file for the same dataset and year has been replaced. It was also processed by the old pipeline's
     current version, or close to it.
   - Copy it from the old pipeline's `giapdataprocessing` container to the `ingest` container, straight from one
     storage account to the other, so the file is never downloaded. The old pipeline kept it as
     `<folder>/processed/<zip>_processed_<time>`; give it back its original name, e.g. `ks2/upload/NPD_KS2_2026_F.zip`.
     Pupil premium uploads were kept as `pupil-premium/raw/PP_Source_<time>.zip`; name one after its data file, e.g.
     `pupil-premium/upload/NPD_pupil-premium_2627_F.zip`.

     ```sh
     az storage blob copy start --auth-mode login --account-name <ingest account> \
       --destination-container ingest --destination-blob ks2/upload/NPD_KS2_2026_F.zip \
       --source-uri "<the processed zip's URL, with a read SAS>"
     ```

   - Wait for it with `ingest-status`, then compare. The old pipeline's run ID isn't needed: its rejected rows are
     found from when it processed the data file.

     ```sh
     verify compare --scope keys --detail --max-ru <n> --file ks2/NPD_KS2_2026_F.zip
     ```

   - In the prepared downloads, expect differences in the `MAT/` and `SAT/` files of older data files. Each side
     wrote them from the trusts' schools at the time it processed the file, and those have changed since. The `LA/`
     and `School/` files don't depend on them.

3. **Compare after every new file.** Until the switch-over, each new zip goes to both pipelines, followed by a
   `compare --scope keys` for it.

Production is clean, and ready for the switch-over, when all three report no differences that haven't been accepted.
