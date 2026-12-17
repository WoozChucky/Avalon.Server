#!/usr/bin/env bash
# Trivy's misconfiguration scan of the deployed images' Dockerfiles (dotnet-pr.yml, job charts): among others DS-0002,
# an image whose last USER is root. Fails on a HIGH or CRITICAL finding that .trivyignore.yaml does not list.
# Needs trivy.
set -euo pipefail
cd "$(dirname "$0")/../.."
export MSYS_NO_PATHCONV=1

dockerfiles=(
  src/Server/Avalon.Api/Dockerfile
  src/Server/Avalon.Balance.Service/Dockerfile
  src/Server/Avalon.Crashes.Worker/Dockerfile
  src/Server/Avalon.Server.World/Dockerfile
)
# A new deployed image must be added above, or it would go unscanned (publish-server builds what dotnet-pr.yml lists).
for f in src/Server/*/Dockerfile; do
  printf '%s\n' "${dockerfiles[@]}" | grep -qx "$f" || { echo "::error::$f is not scanned by $0"; exit 1; }
done

status=0
for f in "${dockerfiles[@]}"; do
  echo "scanning $f"
  trivy config --severity HIGH,CRITICAL --exit-code 1 --ignorefile .trivyignore.yaml "$f" || status=1
done
exit $status
