# Ingest test data

Tools for choosing which of production's zips to anonymise, and for running the new pipeline locally over the
anonymised zips, again and again as fixes go in.

Real files are never downloaded: the verification tool's `anonymise` command streams them from production into the
test environment's `verification` container (see [Anonymising production files](../../docs/verification.md#anonymising-production-files)).

## Choosing the zips

```sh
./inventory.sh > ~/inventory.tsv                                     # blob names, sizes and dates only
python3 -I select_files.py ~/inventory.tsv > ~/selection.tsv         # chooses the zips, and says why
python3 -I anonymise_manifest.py ~/selection.tsv > ~/manifest.json   # the manifest for anonymise
```

`select_files.py` chooses zips that exercise every path through the pipeline: several years and maturities of each NPD
dataset, current and older pupil premium files, FE pupil premium and SEN files, CLA files, and uploads the old
pipeline failed on. `anonymise_manifest.py` lists them in the order the old pipeline processed them, and leaves out
any with the same name as another (the anonymise manifest needs unique targets).

Pupil premium zips aren't chosen automatically. The old pipeline kept its uploads as
`pupil-premium/raw/PP_Source_<time>.zip`, without their names, and `processed/` has only its output CSVs. To add them,
run `--list-columns` on a manifest of the `PP_Source_` zips with placeholder targets; it lists each zip's data file,
e.g. `NPD_pupil-premium_2627_F.txt`. Then add them to the manifest in upload order, with targets named after their
data files (`pupil-premium/NPD_pupil-premium_2627_F.zip`). A reissued file needs a different target name, e.g. with
`_reissued`, as the pipeline doesn't process an upload with the same name as one that succeeded.

Then follow the verification docs' steps with `~/manifest.json`: `--list-columns`, classify the columns in
`anonymisation.json`, and `anonymise`.

## Running the pipeline over them

Download the anonymised files from the test environment's `verification` container:

```sh
az storage blob download-batch --account-name s189t01giaptsingestsa --auth-mode login \
  --source verification --pattern 'files/*' --destination ~/giap-anonymised
```

Then, with Podman (or Docker, with `PODMAN=docker`) and the .NET SDK:

```sh
python3 -I ingest_loop.py run ~/giap-anonymised/files                  # everything
python3 -I ingest_loop.py run ~/giap-anonymised/files --folders ks2    # just some folders
python3 -I ingest_loop.py down                                         # stop the test containers
python3 -I ingest_loop.py purge                                        # and remove the test database
```

Each run builds the Worker from the working tree, resets a test Postgres and Azurite in Podman (GIAS is imported once
and kept), and feeds the zips to the real Worker in the manifest's order, checking each does what it should. It then
replays some zips and checks the data doesn't change. Results go to `results/<time>-<commit>/` in the files' folder,
with `summary.md` and `compare.md` (what changed since the last run). See the docstring in `ingest_loop.py` for the
details.

`harness.cs` is a .NET file-based app the loop uses to enqueue Worker jobs and work with Azurite.
