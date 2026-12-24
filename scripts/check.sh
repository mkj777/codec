#!/usr/bin/env bash
# Builds and tests everything, or only the parts named: check.sh ui app core. CI calls the same script.
set -euo pipefail
cd "$(dirname "$0")/.."
export PATH="$PATH:/c/Program Files (x86)/Microsoft Visual Studio/Installer"

ui() {
  cd ui
  pnpm install --frozen-lockfile --silent
  pnpm exec tsc --noEmit
  pnpm exec vite build --logLevel warn
  cd ..
}

app() {
  cargo test --locked --quiet --profile fast -p codec
  cargo build --locked --quiet --profile fast -p codec
}

core() {
  dotnet publish core/core.csproj -c Release -o target/core -v quiet -nologo
  dotnet test Codec.Tests/Codec.Tests.csproj -c Release -v quiet -nologo
}

[ $# -gt 0 ] || set -- ui app core
for part in "$@"; do
  echo "== $part"
  "$part"
done
echo "All checks passed."
