#!/usr/bin/env sh
set -eu

repository_root=$(CDPATH= cd "$(dirname "$0")/../.." && pwd)
fixture=$(mktemp -d "${TMPDIR:-/tmp}/TalksOps.PackageVersion.Tests.XXXXXX")
trap 'rm -rf "$fixture"' 0
project_root="$fixture/project with spaces"
hook="$project_root/scripts/azd/set-package-version.sh"
mkdir -p "$project_root/scripts/azd" "$fixture/bin"
cp "$repository_root/scripts/azd/set-package-version.sh" "$hook"

cat > "$fixture/bin/date" <<'EOF'
#!/usr/bin/env sh
[ "$#" -eq 2 ] && [ "$1" = '-u' ] && [ "$2" = '+%Y%m%d' ] || exit 1
printf '%s\n' '20270105'
EOF
cat > "$fixture/bin/azd" <<'EOF'
#!/usr/bin/env sh
printf '%s\n' "$@" > "$AZD_TEST_ARGUMENTS"
exit "${AZD_TEST_EXIT_CODE:-0}"
EOF
chmod +x "$fixture/bin/date" "$fixture/bin/azd"
PATH="$fixture/bin:$PATH"
export PATH
AZD_TEST_ARGUMENTS="$fixture/arguments"
export AZD_TEST_ARGUMENTS

fail() {
  printf '%s\n' "$1" >&2
  exit 1
}

passed=0
while IFS='|' read -r name major previous_date previous_revision expected display expected_error exit_code environment_name; do
  rm -f "$AZD_TEST_ARGUMENTS"
  environment_name=${environment_name:-$name}
  version_file="$project_root/.azure/$environment_name/package-version.props"
  if AZURE_ENV_NAME="$environment_name" MAJOR_VERSION="$major" PACKAGE_DATE="$previous_date" \
      PACKAGE_REVISION="$previous_revision" AZD_TEST_EXIT_CODE="${exit_code:-0}" \
      sh "$hook" > "$fixture/output" 2>&1; then
    status=0
  else
    status=$?
  fi

  if [ -n "$expected_error" ]; then
    [ "$status" -ne 0 ] || fail "$name: expected the hook to fail."
    grep -F "$expected_error" "$fixture/output" > /dev/null ||
      { cat "$fixture/output" >&2; fail "$name: missing expected error."; }
    [ ! -f "$version_file" ] || fail "$name: rejected reservation generated properties."
    if [ "$name" != 'azd-failure' ] && [ -f "$AZD_TEST_ARGUMENTS" ]; then
      fail "$name: rejected reservation updated AZD."
    fi
  else
    [ "$status" -eq 0 ] ||
      { cat "$fixture/output" >&2; fail "$name: unexpected failure."; }
    for property in Version AssemblyVersion FileVersion; do
      grep -F "<$property>$expected</$property>" "$version_file" > /dev/null ||
        fail "$name: $property must be $expected."
    done
    grep -F "<InformationalVersion>$display</InformationalVersion>" "$version_file" > /dev/null ||
      fail "$name: display version must be $display."
    printf '%s\n' env set PACKAGE_DATE=20270105 "PACKAGE_REVISION=${expected##*.}" \
      --environment "$environment_name" --cwd "$project_root" --no-prompt > "$fixture/expected-arguments"
    cmp -s "$AZD_TEST_ARGUMENTS" "$fixture/expected-arguments" ||
      fail "$name: unexpected AZD reservation arguments."
  fi

  printf 'Passed: %s\n' "$name"
  passed=$((passed + 1))
done <<'CASES'
first-package||||1.2701.5.1|1.2701.05.1|||
same-day||20270105|8|1.2701.5.9|1.2701.05.9|||
new-day||20270104|65534|1.2701.5.1|1.2701.05.1|||
new-year|2|20261231|7|2.2701.5.1|2.2701.05.1|||
other-environment|3|||3.2701.5.1|3.2701.05.1|||other-env
last-revision|65534|20270105|65533|65534.2701.5.65534|65534.2701.05.65534|||
leading-zeros|0002|20270105|0008|2.2701.5.9|2.2701.05.9|||
leap-year||20240229|1|1.2701.5.1|1.2701.05.1|||
bad-major|abc|||||MAJOR_VERSION||
negative-major|-1|||||MAJOR_VERSION||
major-overflow|65535|||||MAJOR_VERSION||
integer-overflow|99999999999999999999|||||MAJOR_VERSION||
partial-state||20270105||||PACKAGE_DATE and PACKAGE_REVISION||
missing-date|||1|||PACKAGE_DATE and PACKAGE_REVISION||
bad-date||20270230|1|||PACKAGE_DATE and PACKAGE_REVISION||
invalid-leap-day||20250229|1|||PACKAGE_DATE and PACKAGE_REVISION||
invalid-year||00000101|1|||PACKAGE_DATE and PACKAGE_REVISION||
escaped-date||2027\060105|1|||PACKAGE_DATE and PACKAGE_REVISION||
bad-revision||20270105|0|||PACKAGE_DATE and PACKAGE_REVISION||
future-date||20270106|1|||in the future||
exhausted-revision||20270105|65534|||limit of 65534||
invalid-environment||||||AZURE_ENV_NAME||..
azd-failure||||||Reserving the package revision|1|
CASES

printf 'All %s POSIX package-version tests passed.\n' "$passed"
