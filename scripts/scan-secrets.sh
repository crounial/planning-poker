#!/usr/bin/env bash
# Looks through the files git knows about (tracked, plus new files that are not ignored) for things that must never be
# in this public repository: private keys, GitHub and Azure credentials, local paths and personal e-mail addresses.
# Run it before every push:   scripts/scan-secrets.sh
# Exit code 0 means nothing was found; 1 means a match was printed; nothing here ever prints the match's value for
# the credential patterns (only file, line and the pattern's name).
set -u
cd "$(dirname "$0")/.." || exit 2

found=0

# name|regex (extended, case-sensitive). The first group is only ever reported by name.
secret_patterns=(
  'private key block|-----BEGIN [A-Z ]*PRIVATE KEY-----'
  'GitHub token|gh[pousr]_[A-Za-z0-9]{30,}'
  'GitHub fine-grained token|github_pat_[A-Za-z0-9_]{20,}'
  'Azure storage or service bus key|(AccountKey|SharedAccessKey)=[A-Za-z0-9+/=]{30,}'
  'Azure SAS signature|[?&]sig=[A-Za-z0-9%+/=]{30,}'
  'connection string with a real-looking password|Password=[^;<{$"'"'"' ]{8,};'
  'JWT|eyJ[A-Za-z0-9_-]{15,}\.eyJ[A-Za-z0-9_-]{15,}\.[A-Za-z0-9_-]{10,}'
)

# Local paths and addresses are reported with their text, since they are not secrets.
text_patterns=(
  'local path|/home/[a-z][a-z0-9._-]*/|/Users/[A-Za-z][A-Za-z0-9._-]*/|[A-Z]:\\Users\\|/workspace/'
  'e-mail address|[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}'
)

# Known harmless fixtures: "pattern name|file". Each is a deliberately fake value that a test feeds to the app.
allowed=(
  'private key block|tests/PlanningPoker.Api.Tests/Auth/GitHubPureTests.cs'
  'e-mail address|tests/PlanningPoker.Api.Tests/Rooms/GitHub/GitHubIssueLinkParserTests.cs'
  'e-mail address|web/src/app/rooms/github-link.spec.ts'
)

is_allowed() {
  local entry
  for entry in "${allowed[@]}"; do
    [ "$entry" = "$1|$2" ] && return 0
  done
  return 1
}

# Files that are binary, generated or lock files are skipped.
mapfile -t files < <(git ls-files -co --exclude-standard | grep -Ev '\.(png|jpg|jpeg|gif|webp|ico|woff2?|ttf|pdf|zip)$|package-lock\.json$|\.Designer\.cs$|^scripts/scan-secrets\.sh$' | sort -u)

for entry in "${secret_patterns[@]}"; do
  name=${entry%%|*}
  regex=${entry#*|}
  while IFS=: read -r file line _; do
    [ -n "$file" ] || continue
    is_allowed "$name" "$file" && continue
    echo "SECRET  $name: $file:$line"
    found=1
  done < <(grep -nIE -- "$regex" "${files[@]}" 2>/dev/null)
done

for entry in "${text_patterns[@]}"; do
  name=${entry%%|*}
  regex=${entry#*|}
  while IFS= read -r hit; do
    [ -n "$hit" ] || continue
    is_allowed "$name" "${hit%%:*}" && continue
    # Allowed: the GitHub no-reply address, and reserved example domains.
    case "$hit" in
      *users.noreply.github.com*|*@example.com*|*@example.org*|*@example.net*|*.example*|*@localhost*) continue ;;
    esac
    echo "PERSONAL $name: $hit"
    found=1
  done < <(grep -nIEo -H -- "$regex" "${files[@]}" 2>/dev/null)
done

if [ "$found" -eq 0 ]; then
  echo "scan-secrets: nothing found in ${#files[@]} files"
fi
exit "$found"
