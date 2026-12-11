#!/usr/bin/env bash
# Converts Oxide extensions compiled against Unity (e.g. Oxide.Ext.MyExtension.dll) so they run
# on Ferrite.
#
# The launcher for Linux: it prepares the system with linux/bootstrap.sh (the system libraries
# pwsh needs, and pwsh itself on .NET 11), then runs common/Convert-ExtensionToFerrite.ps1 with
# the same parameters. On Windows, use Convert-ExtensionToFerrite.ps1 instead.
#
# For the parameters and the examples: ./Convert-ExtensionToFerrite.sh --help (or -h, -Help).
# The help needs nothing: it is shown without installing or downloading anything.
set -euo pipefail

FERRITE_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=linux/bootstrap.sh
. "$FERRITE_ROOT/linux/bootstrap.sh"
script="$FERRITE_ROOT/common/Convert-ExtensionToFerrite.ps1"

ferrite_normalize_arguments "$@"
set -- ${FERRITE_ARGS[@]+"${FERRITE_ARGS[@]}"}

if ferrite_wants_help "$@"; then
    ferrite_show_help "$script" "$(ferrite_tools_dir "$@")"
    exit 0
fi

ferrite_prepare "$@"
exec "$FERRITE_PWSH" -NoProfile -File "$script" "$@"
