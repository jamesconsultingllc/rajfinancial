#!/usr/bin/env bash
# Regression tests for .github/scripts/report-inspectcode.cs.
# Run from the repository root: bash .github/scripts/report-inspectcode.tests.sh
set -u

script=".github/scripts/report-inspectcode.cs"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# Build the script once; each case then runs the compiled app.
dotnet build "$script" -nologo -v q >/dev/null || { echo "FAIL: script does not build"; exit 1; }

printf '%s\n' 'src/App/Changed.cs' 'src/App/Other.cs' > "$work/changed.txt"

failures=0

# expect <name> <sarif-json> <ignored-rules> <exit-code> [text that must appear in the output]
expect() {
  local name="$1" sarif="$2" ignored="$3" want="$4" needle="${5:-}"
  printf '%s' "$sarif" > "$work/case.sarif"
  local out code
  out="$(dotnet run --no-build "$script" -- "$work/case.sarif" "$work/changed.txt" "$ignored" 2>&1)"
  code=$?
  if [ "$code" -ne "$want" ] || { [ -n "$needle" ] && ! grep -qF -- "$needle" <<<"$out"; }; then
    echo "FAIL: $name (exit $code, want $want)"
    echo "$out" | sed 's/^/    /'
    failures=$((failures + 1))
  else
    echo "ok:   $name"
  fi
}

result() { # <level> <ruleId> <uri>
  printf '{"ruleId":"%s","level":"%s","message":{"text":"msg"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"%s"},"region":{"startLine":7}}}]}' "$2" "$1" "$3"
}

expect "no runs"                 '{}' "" 0
expect "run without results"     '{"runs":[{}]}' "" 0
expect "empty results"           '{"runs":[{"results":[]}]}' "" 0
expect "warning in changed file" "{\"runs\":[{\"results\":[$(result warning R1 'src\\App\\Changed.cs')]}]}" "" 1 "::error file=src/App/Changed.cs,line=7,title=R1::msg"
expect "level ignores case"      "{\"runs\":[{\"results\":[$(result Warning R1 src/App/Changed.cs)]}]}" "" 1 "title=R1"
expect "file ignores case"       "{\"runs\":[{\"results\":[$(result warning R1 SRC/app/changed.cs)]}]}" "" 1 "title=R1"
expect "note is not blocking"    "{\"runs\":[{\"results\":[$(result note R1 src/App/Changed.cs)]}]}" "" 0
expect "unchanged file"          "{\"runs\":[{\"results\":[$(result warning R1 src/App/Untouched.cs)]}]}" "" 0
expect "ignored rule"            "{\"runs\":[{\"results\":[$(result warning R1 src/App/Changed.cs)]}]}" "R0,R1" 0
expect "ignored rule any case"   "{\"runs\":[{\"results\":[$(result warning R1 src/App/Changed.cs)]}]}" "r1" 0
expect "ignore list not trimmed" "{\"runs\":[{\"results\":[$(result warning R1 src/App/Changed.cs)]}]}" "R0, R1" 1 "title=R1"
expect "missing ruleId not ignored" '{"runs":[{"results":[{"level":"warning","message":{"text":"m"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"}}}]}]}]}' "" 1 "file=src/App/Changed.cs"
expect "no locations"            '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"}}]}]}' "" 0
expect "empty locations"         '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[]}]}]}' "" 0
expect "logical location only"   '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[{"logicalLocations":[{"name":"X"}]}]}]}]}' "" 0
expect "null location"           '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[null]}]}]}' "" 0
expect "null physicalLocation"   '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[{"physicalLocation":null}]}]}]}' "" 0
expect "null artifactLocation"   '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[{"physicalLocation":{"artifactLocation":null}}]}]}]}' "" 0
expect "null uri"                '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":null}}}]}]}]}' "" 0
expect "null locations"          '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":null}]}]}' "" 0
expect "null region"             '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"},"region":null}}]}]}]}' "" 1 "line=1,title=R1"
expect "null message"            '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":null,"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"}}}]}]}]}' "" 1 "title=R1::"
expect "null results"            '{"runs":[{"results":null}]}' "" 0
expect "null run"                '{"runs":[null]}' "" 0
expect "null result"             '{"runs":[{"results":[null]}]}' "" 0
expect "root not an object"      '[]' "" 0
expect "numeric level"           '{"runs":[{"results":[{"ruleId":"R1","level":3,"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"}}}]}]}]}' "" 0
expect "numeric startLine only"  '{"runs":[{"results":[{"ruleId":"R1","level":"warning","locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"},"region":{"startLine":"x"}}}]}]}]}' "" 1 "line=1,title=R1"
expect "fractional startLine"    '{"runs":[{"results":[{"ruleId":"R1","level":"warning","locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"},"region":{"startLine":1.5}}}]}]}]}' "" 1 "line=1,title=R1"
expect "missing region"          '{"runs":[{"results":[{"ruleId":"R1","level":"warning","message":{"text":"m"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/App/Changed.cs"}}}]}]}]}' "" 1 "line=1,title=R1"

if [ "$failures" -ne 0 ]; then
  echo "$failures case(s) failed"
  exit 1
fi
echo "all cases passed"
