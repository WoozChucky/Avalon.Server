#!/usr/bin/env bash
# Trivy's misconfiguration scan of the server charts (dotnet-pr.yml, job charts). Each chart is rendered with the
# values its ci/test.sh uses for the homelab's shape, which set no securityContext, so the scan judges the charts'
# own defaults. Fails on a HIGH or CRITICAL finding that .trivyignore.yaml does not list. Needs helm and trivy.
set -euo pipefail
cd "$(dirname "$0")/../.."
# Git Bash on Windows would otherwise rewrite arguments such as the rendered directory into Windows paths.
export MSYS_NO_PATHCONV=1

out="$(mktemp -d)"
trap 'rm -rf "$out"' EXIT
render() {
  local chart=$1
  shift
  helm template "$(basename "$chart")" "$chart" "$@" > "$out/$(basename "$chart").yaml"
  echo "rendered $chart"
}
render src/Server/Avalon.Api/Helm/avalon-api -f src/Server/Avalon.Api/Helm/avalon-api/ci/homelab-values.yaml
render src/Server/Avalon.Balance.Service/Helm/avalon-balance --set existingSecret=avalon-balance
render src/Server/Avalon.Crashes.Worker/Helm/avalon-crashes -f src/Server/Avalon.Crashes.Worker/Helm/avalon-crashes/ci/test-values.yaml
render src/Server/Avalon.Server.World/Helm/avalon-world -f src/Server/Avalon.Server.World/Helm/avalon-world/ci/authentication-values.yaml \
  --set server.cache.host=redis:6379 --set existingSecret=avalon-world

# A new chart must be added above, or it would go unscanned.
for chart in src/Server/*/Helm/*/Chart.yaml; do
  name="$(basename "$(dirname "$chart")")"
  [[ -s "$out/$name.yaml" ]] || { echo "::error::$name is not rendered by $0"; exit 1; }
done

trivy config --severity HIGH,CRITICAL --exit-code 1 --ignorefile .trivyignore.yaml "$out"
