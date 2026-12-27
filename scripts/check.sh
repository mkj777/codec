#!/usr/bin/env bash
# Builds and tests everything, or only the parts named: check.sh ui app core website. CI calls the same script.
set -euo pipefail
cd "$(dirname "$0")/.."
export PATH="$PATH:/c/Program Files (x86)/Microsoft Visual Studio/Installer"

ui() {
  cd ui
  pnpm install --frozen-lockfile --silent
  pnpm exec tsc --noEmit
  node --test tests/*.test.js
  pnpm exec vite build --logLevel warn
  cd ..
}

app() {
  cargo test --locked --quiet --profile fast -p codec -p shell
  cargo build --locked --quiet --profile fast -p codec
}

core() {
  dotnet publish core/core.csproj -c Release -o target/core -v quiet -nologo
  dotnet build Codec.Tests/Codec.Tests.csproj -c Release -v quiet -nologo -clp:ErrorsOnly
  local name="FullyQualifiedName" jobs=()
  local clicks="$name~Ui.SettingsClickTests" layout="$name~Ui.LayoutTests"
  for tests in \
    "$clicks.T|$clicks.R" \
    "$clicks&$name!~Ui.SettingsClickTests.T&$name!~Ui.SettingsClickTests.R" \
    "$layout" \
    "$name!~Ui.SettingsClickTests&$name!~Ui.LayoutTests"; do
    dotnet test Codec.Tests/Codec.Tests.csproj -c Release -v quiet -nologo --no-build --logger "console;verbosity=minimal" --filter "$tests" &
    jobs+=($!)
  done
  for job in "${jobs[@]}"; do wait "$job"; done
}

website() {
  cd website
  pnpm install --frozen-lockfile --silent
  pnpm exec playwright install chromium
  local jobs=()
  pnpm check & jobs+=($!)
  pnpm test & jobs+=($!)
  pnpm run build & jobs+=($!)
  for job in "${jobs[@]}"; do wait "$job"; done
  pnpm e2e
  pnpm lighthouse
  cd ..
}

[ $# -gt 0 ] || set -- ui app core website
for part in "$@"; do
  echo "== $part"
  "$part"
done
echo "All checks passed."
