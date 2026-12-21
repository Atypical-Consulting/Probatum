#!/usr/bin/env bash
# Publishes the language server for each platform, as probatum-language-server-<rid>.zip with the files at the root.
# Usage: pack-language-server.sh <output folder> [rid...]
set -euo pipefail

mkdir -p "$1"
output="$(cd "$1" && pwd)"
shift
rids=("$@")
if [ ${#rids[@]} -eq 0 ]; then
  rids=(win-x64 win-arm64 linux-x64 linux-arm64 osx-x64 osx-arm64)
fi

cd "$(dirname "$0")/../.."
for rid in "${rids[@]}"; do
  folder="$(mktemp -d)"
  dotnet publish src/LanguageServer/Microsoft.CodeAnalysis.LanguageServer/Microsoft.CodeAnalysis.LanguageServer.csproj \
    -c Release -r "$rid" -p:PublishDir="$folder/"
  server="$folder/Microsoft.CodeAnalysis.LanguageServer"
  [ -f "$server" ] || [ -f "$server.exe" ] || { echo "No server for $rid" >&2; exit 1; }
  rm -f "$output/probatum-language-server-$rid.zip"
  python3 -m zipfile -c "$output/probatum-language-server-$rid.zip" "$folder"/*
  rm -rf "$folder"
done
