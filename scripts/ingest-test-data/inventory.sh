#!/usr/bin/env bash
# Lists every blob in the old pipeline's giapdataprocessing container: name, size and last modified time only.
# It reads no blob contents, so the output holds no pupil data and is safe to share.
#
# Usage: inventory.sh [account] > inventory.tsv
#   account  defaults to s115p01sagiaptrx (production)
#
# Needs the Azure CLI. If AZURE_STORAGE_KEY is set, the account key is used (the CLI reads it from the environment,
# so it never appears on a command line). Otherwise it uses your az login, which needs the Storage Blob Data Reader
# role on the account.
set -euo pipefail

account="${1:-s115p01sagiaptrx}"
container="giapdataprocessing"
auth_mode="${AUTH_MODE:-$([[ -n "${AZURE_STORAGE_KEY:-}" ]] && echo key || echo login)}"

printf 'name\tsize\tlast_modified\n'
az storage blob list \
  --account-name "$account" \
  --container-name "$container" \
  --auth-mode "$auth_mode" \
  --num-results '*' \
  --query '[].[name, properties.contentLength, properties.lastModified]' \
  --output tsv
