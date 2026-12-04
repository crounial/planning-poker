#!/usr/bin/env bash
# Compiles and lints infra/main.bicep and checks that infra/main.bicepparam still matches it. Any diagnostic at all
# (error or warning) fails the script. The values below are dummies that only have to pass the parameter rules.
#
#   scripts/validate-infra.sh            uses `bicep` from PATH (preinstalled on Microsoft-hosted agents)
#   BICEP=/path/to/bicep scripts/validate-infra.sh
set -euo pipefail

cd "$(dirname "$0")/.."
bicep_cmd="${BICEP:-bicep}"
"$bicep_cmd" --version

export WEB_APP_NAME=pp-example
export GITHUB_ORGANIZATION=example-org
export GITHUB_CLIENT_ID=example-client-id
export SQL_ADMIN_OBJECT_ID=00000000-0000-0000-0000-000000000000
export SQL_ADMIN_LOGIN=example-admin-group

diagnostics=""
for step in "build infra/main.bicep --stdout" "lint infra/main.bicep" "build-params infra/main.bicepparam --stdout"; do
  # shellcheck disable=SC2086
  if ! output=$("$bicep_cmd" $step 2>&1 >/dev/null); then
    diagnostics+="bicep ${step}"$'\n'"${output}"$'\n'
  elif [ -n "$output" ]; then
    diagnostics+="bicep ${step}"$'\n'"${output}"$'\n'
  fi
done

if [ -n "$diagnostics" ]; then
  printf '%s\n' "$diagnostics" >&2
  echo "Bicep reported diagnostics. Fix them (0 warnings allowed)." >&2
  exit 1
fi

echo "Bicep: build, lint and parameters clean."
