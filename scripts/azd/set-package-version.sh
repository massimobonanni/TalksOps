#!/usr/bin/env sh
set -eu
LC_ALL=C
export LC_ALL

fail() {
  printf '%s\n' "$1" >&2
  exit 1
}

normalize_version_number() {
  case "$1" in
    ''|*[!0-9]*) return 1 ;;
  esac
  number=$(printf '%s' "$1" | sed 's/^0*//')
  number=${number:-0}
  [ "${#number}" -le 5 ] && [ "$number" -le 65534 ] || return 1
  printf '%s' "$number"
}

is_calendar_date() {
  case "$1" in
    ''|*[!0-9]*) return 1 ;;
  esac
  LC_ALL=C awk -v value="$1" 'BEGIN {
    if (length(value) != 8 || value ~ /[^0-9]/) exit 1
    year = substr(value, 1, 4) + 0
    month = substr(value, 5, 2) + 0
    day = substr(value, 7, 2) + 0
    if (year < 1 || month < 1 || month > 12 || day < 1) exit 1
    split("31 28 31 30 31 30 31 31 30 31 30 31", days, " ")
    if (year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)) days[2] = 29
    exit day > days[month] ? 1 : 0
  }'
}

environment_name=${AZURE_ENV_NAME:-}
case "$environment_name" in
  ''|[!A-Za-z0-9]*|*[!A-Za-z0-9_.-]*)
    fail 'A valid AZURE_ENV_NAME is required. Run this script through the AZD prepackage hook.' ;;
esac

major=$(normalize_version_number "${MAJOR_VERSION:-1}") ||
  fail 'MAJOR_VERSION must be an integer between 0 and 65534.'
package_date=$(LC_ALL=C date -u '+%Y%m%d') ||
  fail 'Reading the current UTC date failed.'
previous_date=${PACKAGE_DATE:-}
previous_revision=${PACKAGE_REVISION:-}
revision=1

if [ -n "$previous_date" ] || [ -n "$previous_revision" ]; then
  state_error='PACKAGE_DATE and PACKAGE_REVISION must contain a valid yyyyMMdd date and a revision between 1 and 65534, or both be unset.'
  is_calendar_date "$previous_date" || fail "$state_error"
  previous_revision=$(normalize_version_number "$previous_revision") || fail "$state_error"
  [ "$previous_revision" -ge 1 ] || fail "$state_error"

  if [ "$previous_date" -gt "$package_date" ]; then
    fail 'PACKAGE_DATE is in the future. Check the UTC clock and AZD environment state before packaging.'
  fi

  if [ "$previous_date" = "$package_date" ]; then
    [ "$previous_revision" -lt 65534 ] ||
      fail 'The daily packaging revision has reached the assembly version limit of 65534.'
    revision=$((previous_revision + 1))
  fi
fi

year_month=${package_date#??}
year_month=${year_month%??}
day=${package_date#??????}
minor=$(normalize_version_number "$year_month")
version="$major.$minor.${day#0}.$revision"
display_version="$major.$year_month.$day.$revision"
project_root=$(CDPATH= cd "$(dirname "$0")/../.." && pwd)
environment_directory="$project_root/.azure/$environment_name"
version_file="$environment_directory/package-version.props"

# Reserve the revision before building; a failed package deliberately consumes it.
if ! azd env set "PACKAGE_DATE=$package_date" "PACKAGE_REVISION=$revision" --environment "$environment_name" --cwd "$project_root" --no-prompt; then
  fail "Reserving the package revision in AZD environment '$environment_name' failed."
fi

mkdir -p "$environment_directory"
cat > "$version_file" <<EOF
<Project>
  <PropertyGroup>
    <Version>$version</Version>
    <AssemblyVersion>$version</AssemblyVersion>
    <FileVersion>$version</FileVersion>
    <InformationalVersion>$display_version</InformationalVersion>
    <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>
  </PropertyGroup>
</Project>
EOF

printf "Reserved package version %s for AZD environment '%s'.\n" "$display_version" "$environment_name"
