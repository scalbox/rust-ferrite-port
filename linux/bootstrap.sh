# Prepares a Linux system to run the Ferrite converters.
#
# Not a script to run: Convert-PluginToFerrite.sh and Convert-ExtensionToFerrite.sh source it.
# They turn GNU-style options into PowerShell parameters (ferrite_normalize_arguments), show
# the help without preparing anything (ferrite_show_help), and otherwise call ferrite_prepare
# with their arguments. ferrite_prepare:
#
#   1. checks that the system is x86_64 Linux with glibc (Alpine and other musl systems are
#      not supported: DepotDownloader has no build for them);
#   2. installs, through the distribution's package manager, what pwsh, the .NET runtime and
#      DepotDownloader need and the system lacks: curl, tar, gzip, the CA certificates, and the
#      ICU, OpenSSL, zlib, libstdc++ and libgcc libraries. apt (Debian, Ubuntu), dnf and yum
#      (Fedora, RHEL, Rocky, Alma), zypper (openSUSE) and pacman (Arch) are recognised. Nothing
#      is installed when nothing is missing; otherwise it runs as root, or through sudo;
#   3. finds a pwsh on .NET 11: the one in FERRITE_PWSH if set, the system one, the one in
#      porting/tools/linux-x64/pwsh; if none qualifies, it downloads the official portable
#      PowerShell (7.7 or later) from GitHub into porting/tools/linux-x64/pwsh, checking its
#      SHA-256. The tools of Windows go in porting/tools/win-x64: the two systems can share
#      the project folder without replacing each other's.
#
# It leaves the path of pwsh in FERRITE_PWSH, and in FERRITE_CONVERT_START the time it started,
# from which the converters count their total time. FERRITE_ROOT must be the project folder.
#
# Kept as plain bash with the tools every distribution has (grep, sed, awk, sort): it runs
# before anything else is there.

FERRITE_USER_AGENT='rust-ferrite-port'

ferrite_info() {
    printf '\033[36m%s\033[0m\n' "$*"
}

ferrite_warn() {
    printf '\033[33m%s\033[0m\n' "$*"
}

ferrite_fail() {
    printf '\033[31m%s\033[0m\n' "$*" >&2
    exit 1
}

# Turns the GNU-style options Linux users expect into PowerShell parameters, into the array
# FERRITE_ARGS: --output-path and --OutputPath become -outputpath, --path=/x becomes -path /x,
# and a lone -- is dropped. PowerShell matches parameter names in any case, and also takes a
# unique prefix (-h for -Help).
ferrite_normalize_arguments() {
    FERRITE_ARGS=()
    local argument name
    for argument in "$@"; do
        case "$argument" in
            --)
                ;;
            --[A-Za-z]*=*)
                name="${argument%%=*}"
                name="${name#--}"
                FERRITE_ARGS+=("-${name//-/}" "${argument#*=}")
                ;;
            --[A-Za-z]*)
                name="${argument#--}"
                FERRITE_ARGS+=("-${name//-/}")
                ;;
            *)
                FERRITE_ARGS+=("$argument")
                ;;
        esac
    done
}

# True when the arguments ask for the help: -h, -help, -? or /?, in any case.
ferrite_wants_help() {
    local argument
    for argument in "$@"; do
        case "${argument,,}" in
            -h | -he | -hel | -help | '-?' | '/?')
                return 0
                ;;
        esac
    done
    return 1
}

# Shows the help of a converter without preparing anything: no package is installed and
# nothing is downloaded. The script answers -Help before it needs .NET 11, so any pwsh already
# on the system formats it; without one, the comment-based help is printed from the script.
ferrite_show_help() {
    local script="$1" tools="$2" candidate
    for candidate in "${FERRITE_PWSH:-}" "$(command -v pwsh 2> /dev/null || true)" "$tools/pwsh/pwsh"; do
        if [ -n "$candidate" ] && [ -x "$candidate" ] &&
            "$candidate" -NoProfile -NonInteractive -File "$script" -Help 2> /dev/null; then
            return 0
        fi
    done
    awk '
        /^<#/ { inside = 1; next }
        /^#>/ { exit }
        !inside { next }
        /^\.PARAMETER / {
            if (!parameters) { print ""; print "PARAMETERS"; parameters = 1 }
            print "    -" $2
            describing = 1
            next
        }
        /^\.[A-Z]+$/ { describing = 0; print ""; print substr($0, 2); next }
        describing && length($0) > 0 { print "    " $0; next }
        { print }
    ' "$script"
}

# The folder of the Linux tools, as an absolute path: linux-x64 in porting/tools, or in the
# folder given with -ToolsDir, as FerriteToolchain.ps1 does.
ferrite_tools_dir() {
    local tools="$FERRITE_ROOT/porting/tools"
    while [ $# -gt 0 ]; do
        case "${1,,}" in
            -toolsdir)
                if [ $# -gt 1 ]; then
                    tools="$2"
                fi
                ;;
            -toolsdir:*)
                tools="${1#*:}"
                ;;
        esac
        shift
    done
    case "$tools" in
        /*) ;;
        *) tools="$PWD/$tools" ;;
    esac
    printf '%s\n' "${tools%/}/linux-x64"
}

# The shared libraries the dynamic loader knows, one per line.
ferrite_libraries() {
    if command -v ldconfig > /dev/null 2>&1; then
        ldconfig -p 2> /dev/null
    elif [ -x /sbin/ldconfig ]; then
        /sbin/ldconfig -p 2> /dev/null
    fi
}

ferrite_has_library() {
    # Read whole first: grep -q stops early, and a pipe from ldconfig would then fail with
    # SIGPIPE under pipefail.
    local libraries
    libraries="$(ferrite_libraries || true)"
    grep -Eq "^[[:space:]]*($1)[[:space:]]" <<< "$libraries"
}

ferrite_has_certificates() {
    local bundle
    for bundle in /etc/ssl/certs/ca-certificates.crt /etc/pki/tls/certs/ca-bundle.crt \
        /etc/ssl/ca-bundle.pem /etc/ssl/cert.pem; do
        if [ -s "$bundle" ]; then
            return 0
        fi
    done
    return 1
}

# The requirements the system lacks, by logical name.
ferrite_missing_requirements() {
    local missing=()
    command -v curl > /dev/null 2>&1 || missing+=(curl)
    command -v tar > /dev/null 2>&1 || missing+=(tar)
    command -v gzip > /dev/null 2>&1 || missing+=(gzip)
    ferrite_has_certificates || missing+=(certificates)
    ferrite_has_library 'libssl\.so\.3|libssl\.so\.1\.1' || missing+=(openssl)
    ferrite_has_library 'libz\.so\.1' || missing+=(zlib)
    ferrite_has_library 'libstdc\+\+\.so\.6' || missing+=(libstdc++)
    ferrite_has_library 'libgcc_s\.so\.1' || missing+=(libgcc)
    ferrite_has_library 'libicuuc\.so\.[0-9]+' || missing+=(icu)
    if [ ${#missing[@]} -gt 0 ]; then
        printf '%s\n' "${missing[@]}"
    fi
}

ferrite_package_manager() {
    local manager
    for manager in apt-get dnf yum zypper pacman; do
        if command -v "$manager" > /dev/null 2>&1; then
            printf '%s\n' "$manager"
            return 0
        fi
    done
    return 1
}

# The first of the given apt packages the repositories have.
ferrite_apt_first() {
    local package
    for package in "$@"; do
        if apt-cache show "$package" > /dev/null 2>&1; then
            printf '%s\n' "$package"
            return 0
        fi
    done
    return 1
}

# The package that provides a logical requirement, for the given package manager. ICU and
# OpenSSL carry their version in the package name on Debian and Ubuntu: the newest one the
# repositories have is taken.
ferrite_package_name() {
    local manager="$1" requirement="$2"
    case "$manager:$requirement" in
        *:curl | *:tar | *:gzip) printf '%s\n' "$requirement" ;;
        *:certificates) printf '%s\n' ca-certificates ;;

        apt-get:icu)
            apt-cache pkgnames libicu 2> /dev/null | grep -E '^libicu[0-9]+(t64)?$' | sort -V | tail -n 1 ;;
        apt-get:openssl) ferrite_apt_first libssl3t64 libssl3 libssl1.1 ;;
        apt-get:zlib) printf '%s\n' zlib1g ;;
        apt-get:libstdc++) printf '%s\n' libstdc++6 ;;
        apt-get:libgcc) ferrite_apt_first libgcc-s1 libgcc1 ;;

        dnf:icu | yum:icu) printf '%s\n' libicu ;;
        dnf:openssl | yum:openssl) printf '%s\n' openssl-libs ;;
        dnf:zlib | yum:zlib) printf '%s\n' zlib ;;
        dnf:libstdc++ | yum:libstdc++) printf '%s\n' libstdc++ ;;
        dnf:libgcc | yum:libgcc) printf '%s\n' libgcc ;;

        zypper:icu) printf '%s\n' libicu ;;
        zypper:openssl) printf '%s\n' libopenssl3 ;;
        zypper:zlib) printf '%s\n' libz1 ;;
        zypper:libstdc++) printf '%s\n' libstdc++6 ;;
        zypper:libgcc) printf '%s\n' libgcc_s1 ;;

        pacman:icu) printf '%s\n' icu ;;
        pacman:openssl) printf '%s\n' openssl ;;
        pacman:zlib) printf '%s\n' zlib ;;
        pacman:libstdc++ | pacman:libgcc) printf '%s\n' gcc-libs ;;
    esac
}

# Runs a command as root: directly when already root, otherwise through sudo.
ferrite_as_root() {
    if [ "$(id -u)" -eq 0 ]; then
        "$@"
    else
        sudo "$@"
    fi
}

ferrite_install_packages() {
    local manager="$1"
    shift
    case "$manager" in
        apt-get) ferrite_as_root env DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends "$@" ;;
        dnf) ferrite_as_root dnf install -y "$@" ;;
        yum) ferrite_as_root yum install -y "$@" ;;
        zypper) ferrite_as_root zypper --non-interactive install "$@" ;;
        pacman) ferrite_as_root pacman -S --needed --noconfirm "$@" ;;
    esac
}

ferrite_install_requirements() {
    local missing
    mapfile -t missing < <(ferrite_missing_requirements)
    if [ ${#missing[@]} -eq 0 ]; then
        return 0
    fi

    local manager
    if ! manager="$(ferrite_package_manager)"; then
        ferrite_fail "Missing: ${missing[*]}. No known package manager (apt-get, dnf, yum, zypper, pacman) to install them: install them by hand."
    fi
    if [ "$(id -u)" -ne 0 ] && ! command -v sudo > /dev/null 2>&1; then
        ferrite_fail "Missing: ${missing[*]}. Run this script as root, or install sudo, so that $manager can install them."
    fi

    ferrite_info "Missing system requirements: ${missing[*]}. Installing them with $manager ..."
    if [ "$manager" = apt-get ]; then
        # A fresh system or container has empty package lists.
        ferrite_as_root env DEBIAN_FRONTEND=noninteractive apt-get update -q || ferrite_fail 'apt-get update failed'
    fi

    # ICU is installed on its own: when it cannot be, .NET runs without it (see below).
    local packages=() icu_package='' requirement package
    for requirement in "${missing[@]}"; do
        package="$(ferrite_package_name "$manager" "$requirement")"
        if [ -z "$package" ]; then
            if [ "$requirement" != icu ]; then
                ferrite_fail "No $manager package known for $requirement: install it by hand."
            fi
        elif [ "$requirement" = icu ]; then
            icu_package="$package"
        else
            packages+=("$package")
        fi
    done

    if [ ${#packages[@]} -gt 0 ]; then
        ferrite_install_packages "$manager" "${packages[@]}" || ferrite_fail "$manager could not install: ${packages[*]}"
    fi
    if [ -n "$icu_package" ]; then
        ferrite_install_packages "$manager" "$icu_package" || ferrite_warn "$manager could not install $icu_package."
    fi
}

# .NET needs ICU for culture data. Without it, it can still run in invariant mode, which the
# converters are fine with: they only compare names and paths.
ferrite_check_icu() {
    if ! ferrite_has_library 'libicuuc\.so\.[0-9]+'; then
        ferrite_warn 'ICU is not installed: .NET runs in globalization-invariant mode.'
        export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
    fi
}

# Major version of the .NET runtime a pwsh runs on, or 0 when it does not start.
ferrite_pwsh_runtime_major() {
    local major
    major="$("$1" -NoProfile -NonInteractive -Command '[Environment]::Version.Major' 2> /dev/null | tail -n 1 | tr -dc '0-9' || true)"
    printf '%s\n' "${major:-0}"
}

ferrite_download() {
    curl -fsSL --retry 3 -H "User-Agent: $FERRITE_USER_AGENT" -o "$2" "$1"
}

# Downloads the latest stable PowerShell (7.7 or later: it runs on .NET 11) into $1/pwsh.
ferrite_install_pwsh() {
    local tools="$1"
    local json version asset url digest archive staging

    json="$(curl -fsSL --retry 3 -H "User-Agent: $FERRITE_USER_AGENT" \
        https://api.github.com/repos/PowerShell/PowerShell/releases/latest)" ||
        ferrite_fail 'Cannot read the latest PowerShell release from GitHub'
    # The JSON is read as a sequence of "key": "value" pairs, whether it comes indented or not.
    version="$(grep -oE '"tag_name":[[:space:]]*"[^"]*"' <<< "$json" | head -n 1 | sed -E 's/.*"v?([^"]*)"$/\1/')"
    if [ -z "$version" ]; then
        ferrite_fail 'Cannot read the version of the latest PowerShell release'
    fi
    if [ "$(printf '%s\n%s\n' 7.7 "$version" | sort -V | head -n 1)" != 7.7 ]; then
        ferrite_fail "The latest PowerShell release is $version: 7.7 or later is needed, for .NET 11"
    fi

    asset="powershell-$version-linux-x64.tar.gz"
    url="https://github.com/PowerShell/PowerShell/releases/download/v$version/$asset"
    # GitHub publishes the SHA-256 of each asset in its 'digest' field, after its 'name'.
    digest="$(grep -oE '"(name|digest)":[[:space:]]*"[^"]*"' <<< "$json" | awk -v name="\"$asset\"" '
        /^"name":/ { found = (index($0, name) > 0); next }
        found && /sha256:[0-9a-f]+/ { match($0, /sha256:[0-9a-f]+/); print substr($0, RSTART + 7, RLENGTH - 7); exit }')"

    mkdir -p "$tools"
    archive="$tools/download-pwsh-$$.tar.gz"
    ferrite_info "Downloading portable PowerShell $version into $tools/pwsh ..."
    echo "  from $url"
    if ! ferrite_download "$url" "$archive"; then
        rm -f "$archive"
        ferrite_fail "Download failed: $url"
    fi

    if [ -n "$digest" ]; then
        if [ "$(sha256sum "$archive" | awk '{ print $1 }')" != "$digest" ]; then
            rm -f "$archive"
            ferrite_fail "Hash mismatch for $url"
        fi
        echo '  SHA256 hash verified'
    else
        ferrite_warn '  the source publishes no hash: download not verified'
    fi

    # What an interrupted run left behind is removed if possible, but not the staging folder of
    # a run still going on at the same time (its process id ends the name); a staging folder of
    # its own keeps a leftover that cannot be removed from blocking this run.
    local leftover owner
    for leftover in "$tools"/pwsh.partial*; do
        [ -e "$leftover" ] || continue
        owner="${leftover##*.partial-}"
        if [[ "$owner" =~ ^[0-9]+$ ]] && [ "$owner" != "$$" ] && [ -d "/proc/$owner" ]; then
            continue
        fi
        rm -rf "$leftover" 2> /dev/null || true
    done
    staging="$tools/pwsh.partial-$$"
    local hint="Check that $tools is writable, or pass -ToolsDir a folder of your own, outside synced folders such as Dropbox or OneDrive."
    if ! mkdir -p "$staging" || ! tar -xzf "$archive" -C "$staging"; then
        rm -rf "$archive" "$staging" 2> /dev/null || true
        ferrite_fail "Cannot extract $archive into $staging. $hint"
    fi
    rm -f "$archive"
    chmod +x "$staging/pwsh"
    if ! rm -rf "$tools/pwsh" || ! mv "$staging" "$tools/pwsh"; then
        ferrite_fail "Cannot replace $tools/pwsh with the downloaded PowerShell. $hint"
    fi
}

ferrite_resolve_pwsh() {
    local tools="$1" candidate
    local candidates=()
    if [ -n "${FERRITE_PWSH:-}" ]; then
        candidates+=("$FERRITE_PWSH")
    fi
    if command -v pwsh > /dev/null 2>&1; then
        candidates+=("$(command -v pwsh)")
    fi
    candidates+=("$tools/pwsh/pwsh")

    for candidate in "${candidates[@]}"; do
        if [ -x "$candidate" ] && [ "$(ferrite_pwsh_runtime_major "$candidate")" -ge 11 ]; then
            FERRITE_PWSH="$candidate"
            return 0
        fi
    done

    ferrite_info "No pwsh on .NET 11 on this system nor in $tools."
    ferrite_install_pwsh "$tools"
    FERRITE_PWSH="$tools/pwsh/pwsh"
    if [ "$(ferrite_pwsh_runtime_major "$FERRITE_PWSH")" -lt 11 ]; then
        ferrite_fail "The downloaded PowerShell does not start on .NET 11: $FERRITE_PWSH"
    fi
}

ferrite_prepare() {
    # The total time the converters print at the end counts from here, so that installing what
    # is missing is counted too: Unix time in milliseconds, read by FerriteToolchain.ps1.
    if [ -z "${FERRITE_CONVERT_START:-}" ]; then
        FERRITE_CONVERT_START="$(date +%s)000"
        export FERRITE_CONVERT_START
    fi
    if [ "$(uname -s)" != Linux ]; then
        ferrite_fail 'This launcher is for Linux: on Windows, use the .ps1 script of the same name.'
    fi
    if [ "$(uname -m)" != x86_64 ]; then
        ferrite_fail "Only x86_64 Linux is supported, this system is $(uname -m)."
    fi
    local libc
    libc="$(ldd --version 2>&1 || true)"
    if [ -f /etc/alpine-release ] || [[ "${libc,,}" == *musl* ]]; then
        ferrite_fail 'musl-based systems (Alpine, ...) are not supported: DepotDownloader has no build for them.'
    fi

    ferrite_install_requirements
    ferrite_check_icu
    ferrite_resolve_pwsh "$(ferrite_tools_dir "$@")"
    export FERRITE_PWSH
}
