#!/bin/sh
# install.sh - install the UltrafastEngine command-line program and plugins from a release (macOS and Linux, arm64 and x64).
#
# What it does: downloads components.tsv and SHA256SUMS of a release, picks the archives for this computer (the `cli` archive and one
# `plugins.<id>` archive per plugin you ask for), checks each SHA-256 (a mismatch aborts before anything is installed), refuses archives
# that hold absolute paths, `..`, links or ZOS-API files (Ansys property, never installed), and unpacks them into <prefix>.
# It needs no Python and no .NET (the CLI is self-contained). Everything it writes is listed in <prefix>/.ultrafast-install.txt
# (first line `# ultrafast-install 1 <version> <platform>`, then `component<TAB>relative path<TAB>sha256`), which `--uninstall` reads.
#
# Layout: <prefix>/bin/ultrafast, <prefix>/bin/plugins/<id>/plugin.json + lib/... (the folder the CLI searches), and a symlink
# ~/.local/bin/ultrafast unless --no-path. Default prefix: ~/.ultrafast/engine.
#
# Files read: components.tsv (header `# ultrafast <V>`, then tab-separated `name platform file sha256 size requires description`,
# `-` for an empty field) and SHA256SUMS (`<sha256>  <file>`), both written by build/make_release_index.py.
# Test hooks: UF_UNAME_S, UF_UNAME_M, UF_PROC_TRANSLATED (1 = macOS under Rosetta).
# Exit codes: 0 done, 1 error (nothing half-installed after a checksum or archive error), 2 wrong usage.
set -eu

REPO_URL="https://github.com/JosephCodemard/UltrafastEngine"
RECORD_NAME=".ultrafast-install.txt"
TAB="$(printf '\t')"

PLUGINS=""
ALL=0
LIST=0
UNINSTALL=0
NO_PATH=0
YES=0
VERSION="latest"
PREFIX="${UF_PREFIX:-$HOME/.ultrafast/engine}"
BASE_URL=""
PLATFORM=""
TMP=""

die() { printf 'install.sh: error: %s\n' "$*" >&2; exit 1; }
usage_error() { printf 'install.sh: %s\nTry: sh install.sh --help\n' "$*" >&2; exit 2; }
say() { printf '%s\n' "$*"; }
cleanup() { if [ -n "$TMP" ] && [ -d "$TMP" ]; then rm -rf "$TMP"; fi; }
trap cleanup EXIT INT TERM

usage() {
  cat <<'EOF'
Install the UltrafastEngine program (ultrafast) and plugins from a release. No Python needed.

  sh install.sh [--plugins ID ...] [--all] [--list] [--version X|latest] [--prefix DIR]
                [--base-url URL|DIR] [--platform RID] [--no-path] [-y]
  sh install.sh --uninstall [--plugins ID ...] [--prefix DIR] [-y]

  --plugins ID ...   plugins to install (hitran coatings fitting gpu ao twin zemax; twin adds fitting)
  --all              every plugin of this platform
  --list             show the plugins of the release and which are installed, then stop
  --version X        a release version such as 1.0.0 (default: latest)
  --prefix DIR       install here (default: ~/.ultrafast/engine)
  --base-url URL|DIR where components.tsv, SHA256SUMS and the archives are (a web address, or a folder for offline use)
  --platform RID     override detection: linux-x64 linux-arm64 osx-x64 osx-arm64
  --uninstall        remove what this script installed (only the plugins named, if --plugins is given)
  --no-path          do not link ultrafast into ~/.local/bin
  -y                 remove changed files too when uninstalling
  --help             this text

Examples:
  curl -fsSL https://github.com/JosephCodemard/UltrafastEngine/releases/latest/download/install.sh | sh -s -- --plugins coatings hitran
  sh install.sh --base-url ./release-1.0.0 --prefix "$HOME/uf" --plugins coatings
EOF
}

# ------------------------------------------------------------------------------------------------ arguments
while [ $# -gt 0 ]; do
  case "$1" in
    --plugins)
      shift
      while [ $# -gt 0 ]; do
        case "$1" in -*) break ;; esac
        PLUGINS="$PLUGINS $1"
        shift
      done
      continue ;;
    --all) ALL=1 ;;
    --none) ;;
    --list) LIST=1 ;;
    --uninstall) UNINSTALL=1 ;;
    --no-path) NO_PATH=1 ;;
    -y|--yes) YES=1 ;;
    --version) [ $# -ge 2 ] || usage_error "--version needs a value"; VERSION="${2#v}"; shift ;;
    --prefix) [ $# -ge 2 ] || usage_error "--prefix needs a folder"; PREFIX="$2"; shift ;;
    --base-url) [ $# -ge 2 ] || usage_error "--base-url needs a URL or folder"; BASE_URL="$2"; shift ;;
    --platform) [ $# -ge 2 ] || usage_error "--platform needs a name"; PLATFORM="$2"; shift ;;
    -h|--help) usage; exit 0 ;;
    *) usage_error "unknown option: $1" ;;
  esac
  shift
done

case "$PREFIX" in "") usage_error "--prefix is empty" ;; /*) ;; *) PREFIX="$(pwd)/$PREFIX" ;; esac
PREFIX="${PREFIX%/}"
RECORD="$PREFIX/$RECORD_NAME"

# ------------------------------------------------------------------------------------------------ helpers
sha256_of() {
  if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | awk '{print $1}'
  elif command -v shasum >/dev/null 2>&1; then shasum -a 256 "$1" | awk '{print $1}'
  elif command -v openssl >/dev/null 2>&1; then openssl dgst -sha256 "$1" | awk '{print $NF}'
  else die "no SHA-256 tool found (sha256sum, shasum or openssl)"; fi
}

detect_platform() {
  s="${UF_UNAME_S:-$(uname -s)}"
  m="${UF_UNAME_M:-$(uname -m)}"
  case "$m" in
    arm64|aarch64) arch=arm64 ;;
    x86_64|amd64) arch=x64 ;;
    *) die "unsupported processor '$m' (supported: arm64, x64)" ;;
  esac
  case "$s" in
    Darwin)
      os=osx
      tr="${UF_PROC_TRANSLATED:-}"
      if [ -z "$tr" ] && [ "$arch" = x64 ]; then tr="$(sysctl -in sysctl.proc_translated 2>/dev/null || true)"; fi
      if [ "$tr" = 1 ]; then arch=arm64; fi ;;       # a shell under Rosetta on an Apple silicon Mac: use the native build
    Linux)
      os=linux
      if [ -z "${UF_UNAME_S:-}" ] && command -v ldd >/dev/null 2>&1 && ldd --version 2>&1 | grep -qi musl; then
        die "no musl build (Alpine): use the portable CLI with a .NET 10 runtime, or build from source"
      fi ;;
    *) die "unsupported system '$s' (this script is for macOS and Linux; on Windows use install.bat)" ;;
  esac
  printf '%s-%s' "$os" "$arch"
}

base_is_dir() { case "$BASE_URL" in *://*) case "$BASE_URL" in file://*) return 0 ;; *) return 1 ;; esac ;; *) return 0 ;; esac; }
base_dir() { case "$BASE_URL" in file://*) printf '%s' "${BASE_URL#file://}" ;; *) printf '%s' "$BASE_URL" ;; esac; }

fetch() {    # fetch NAME DEST
  if base_is_dir; then
    src="$(base_dir)/$1"
    [ -f "$src" ] || die "$src not found (is --base-url a release folder?)"
    cp "$src" "$2"
  else
    url="${BASE_URL%/}/$1"
    if command -v curl >/dev/null 2>&1; then curl -fL --retry 3 -sS -o "$2" "$url" || die "download failed: $url"
    elif command -v wget >/dev/null 2>&1; then wget -q -O "$2" "$url" || die "download failed: $url"
    else die "neither curl nor wget is installed"; fi
  fi
}

record_has() { [ -f "$RECORD" ] && awk -F '\t' -v c="$1" '$1==c {f=1} END {exit !f}' "$RECORD"; }

safe_rel() {  # true when $1 is a relative path without .. and control characters
  case "$1" in ""|/*|..|../*|*/..|*/../*|*"$TAB"*) return 1 ;; esac
  return 0
}

# rows of components.tsv: "pick NAME" prints the row for this platform, else for "any"
pick() {
  row="$(awk -F '\t' -v n="$1" -v p="$PLATFORM" '/^#/ {next} $1==n && $2==p {print; exit}' "$TSV")"
  if [ -z "$row" ]; then row="$(awk -F '\t' -v n="$1" '/^#/ {next} $1==n && $2=="any" {print; exit}' "$TSV")"; fi
  printf '%s' "$row"
}

known_plugins() { awk -F '\t' '/^#/ {next} $1 ~ /^plugins\./ {sub(/^plugins\./, "", $1); print $1}' "$TSV" | sort -u; }

# ------------------------------------------------------------------------------------------------ uninstall
do_uninstall() {
  [ -f "$RECORD" ] || die "nothing to remove: $RECORD does not exist"
  filter=""
  for id in $PLUGINS; do filter="$filter plugins.$(alias_of "$id")"; done
  removed=0; kept=0
  newrec="$(mktemp)"
  while IFS= read -r line; do
    case "$line" in "#"*) printf '%s\n' "$line" >>"$newrec"; continue ;; "") continue ;; esac
    comp="${line%%"$TAB"*}"; rest="${line#*"$TAB"}"; rel="${rest%%"$TAB"*}"; sum="${rest#*"$TAB"}"
    if [ -n "$filter" ]; then
      case " $filter " in *" $comp "*) ;; *) printf '%s\n' "$line" >>"$newrec"; continue ;; esac
    fi
    if [ "$comp" = link ]; then
      if [ -L "$rel" ]; then
        case "$(readlink "$rel")" in "$PREFIX"/*) rm -f "$rel"; removed=$((removed + 1)) ;; *) say "kept $rel (points elsewhere)" ;; esac
      fi
      continue
    fi
    safe_rel "$rel" || { say "skipped unsafe record entry: $rel"; continue; }
    f="$PREFIX/$rel"
    if [ -f "$f" ] || [ -L "$f" ]; then
      if [ "$YES" = 0 ] && [ -f "$f" ] && [ "$(sha256_of "$f")" != "$sum" ]; then
        say "kept $rel (changed since installation; -y removes it)"; kept=$((kept + 1))
        printf '%s\n' "$line" >>"$newrec"; continue
      fi
      rm -f "$f"; removed=$((removed + 1))
    fi
  done <"$RECORD"
  find "$PREFIX" -depth -type d -exec rmdir {} + 2>/dev/null || true
  if grep -qv '^#' "$newrec"; then cp "$newrec" "$RECORD"; rm -f "$newrec"
  else rm -f "$newrec" "$RECORD"; rmdir "$PREFIX" 2>/dev/null || true; fi
  say "Removed $removed file(s) from $PREFIX ($kept kept)."
  say "pip packages are not touched: remove them with  pip uninstall ultrafast-engine"
}

# plugin aliases (the names build/package.py accepts)
alias_of() {
  case "$1" in transform|transforms|fit) printf 'fitting' ;; digital-twin|mcp) printf 'twin' ;; adaptive-optics|slm|dm) printf 'ao' ;;
    cuda|opencl|metal) printf 'gpu' ;; opticstudio) printf 'zemax' ;; hapi|gas|water) printf 'hitran' ;; coating|thin-film|multilayer) printf 'coatings' ;;
    *) printf '%s' "$1" ;; esac
}

# ------------------------------------------------------------------------------------------------ list
do_list() {
  say "UltrafastEngine $REL_VERSION, plugins for $PLATFORM (prefix $PREFIX)"
  printf '%-10s %9s  %-10s %s\n' plugin size installed description
  awk -F '\t' -v p="$PLATFORM" '/^#/ {next} $1 ~ /^plugins\./ && ($2==p || $2=="any") {print $1 "\t" $5 "\t" $7}' "$TSV" | sort | while IFS="$TAB" read -r name size desc; do
    inst="-"; if record_has "$name"; then inst="[installed]"; fi
    printf '%-10s %7s kB  %-10s %s\n' "${name#plugins.}" "$(( ${size:-0} / 1000 ))" "$inst" "$desc"
  done
  if record_has cli; then say "cli: installed"; else say "cli: not installed (always installed with the first plugin)"; fi
}

# ------------------------------------------------------------------------------------------------ main
[ -n "$PLATFORM" ] || PLATFORM="$(detect_platform)"
case "$PLATFORM" in linux-x64|linux-arm64|osx-x64|osx-arm64) ;; *) die "unsupported platform '$PLATFORM' (linux-x64 linux-arm64 osx-x64 osx-arm64)" ;; esac

if [ -z "$BASE_URL" ]; then
  if [ "$VERSION" = latest ]; then BASE_URL="$REPO_URL/releases/latest/download"; else BASE_URL="$REPO_URL/releases/download/v$VERSION"; fi
fi

if [ "$UNINSTALL" = 1 ]; then do_uninstall; exit 0; fi

TMP="$(mktemp -d)"
TSV="$TMP/components.tsv"; SUMS="$TMP/SHA256SUMS"
fetch components.tsv "$TSV"
fetch SHA256SUMS "$SUMS"
REL_VERSION="$(awk '/^# ultrafast / {print $3; exit}' "$TSV")"
[ -n "$REL_VERSION" ] || die "components.tsv has no '# ultrafast <version>' header"
# the files of a pre-release carry its base version: --version 1.0.0a4 (tag v1.0.0a4) installs a release folder that holds 1.0.0
same_release() {
  [ "$1" = "$2" ] && return 0
  case "$1" in "$2"a[0-9]*|"$2"b[0-9]*|"$2"rc[0-9]*) ;; *) return 1 ;; esac
  rest="${1#"$2"}"; rest="${rest#rc}"; rest="${rest#a}"; rest="${rest#b}"
  case "$rest" in ""|*[!0-9]*) return 1 ;; esac
  return 0
}
if [ "$VERSION" != latest ] && ! same_release "$VERSION" "$REL_VERSION"; then die "release holds version $REL_VERSION, not $VERSION"; fi

if [ "$LIST" = 1 ]; then do_list; exit 0; fi

# the plugins to install: names, aliases, --all, requirements (twin needs fitting)
KNOWN="$(known_plugins)"
WANT=""
if [ "$ALL" = 1 ]; then WANT="$KNOWN"; fi
for id in $PLUGINS; do
  case "$id" in none) continue ;; esac
  id="$(alias_of "$id")"
  printf '%s\n' "$KNOWN" | grep -qx -- "$id" || die "unknown plugin '$id' (known: $(printf '%s' "$KNOWN" | tr '\n' ' '))"
  WANT="$WANT
$id"
done
PLAN_PLUGINS=""
for id in $WANT; do
  req="$(pick "plugins.$id" | awk -F '\t' '{print $6}')"
  [ -n "$req" ] || die "plugin '$id' is not built for $PLATFORM"
  for r in $(printf '%s' "$req" | tr ',' ' '); do
    case "$r" in plugins.*) PLAN_PLUGINS="$PLAN_PLUGINS ${r#plugins.}" ;; esac
  done
  PLAN_PLUGINS="$PLAN_PLUGINS $id"
done
PLAN_PLUGINS="$(printf '%s\n' $PLAN_PLUGINS | sort -u | tr '\n' ' ')"

COMPONENTS="cli"
for id in $PLAN_PLUGINS; do COMPONENTS="$COMPONENTS plugins.$id"; done

# 1. download and verify everything first
STAGE="$TMP/stage"; mkdir -p "$STAGE"
for comp in $COMPONENTS; do
  row="$(pick "$comp")"
  [ -n "$row" ] || die "$comp is not in this release for $PLATFORM"
  file="$(printf '%s' "$row" | awk -F '\t' '{print $3}')"
  want="$(printf '%s' "$row" | awk -F '\t' '{print $4}')"
  case "$file" in */*|""|-*) die "bad file name in components.tsv: $file" ;; esac
  listed="$(awk -v f="$file" '{n=$2; sub(/^\*/, "", n); if (n==f) {print $1; exit}}' "$SUMS")"
  [ -n "$listed" ] || die "$file is not listed in SHA256SUMS"
  [ "$listed" = "$want" ] || die "SHA256SUMS and components.tsv disagree about $file"
  say "downloading $file"
  fetch "$file" "$TMP/$file"
  got="$(sha256_of "$TMP/$file")"
  if [ "$got" != "$want" ]; then
    rm -f "$TMP/$file"
    die "SHA-256 mismatch for $file (expected $want, got $got): nothing was installed"
  fi
  # archive check: no absolute paths, .., links or ZOS-API files
  tar -tzf "$TMP/$file" >"$TMP/members.txt" || die "$file is not a readable .tar.gz"
  while IFS= read -r m; do
    safe_rel "$m" || die "$file holds an unsafe path '$m': refused"
    case "$(printf '%s' "${m##*/}" | tr 'A-Z' 'a-z')" in zosapi*) die "$file holds a ZOS-API file ($m): refused (Ansys property)" ;; esac
  done <"$TMP/members.txt"
  if tar -tvzf "$TMP/$file" | grep -q '^[lh]'; then die "$file holds a link: refused"; fi
  mkdir -p "$STAGE/$comp"
  tar -xzf "$TMP/$file" -C "$STAGE/$comp"
done

# 2. install: drop the old files of these components, copy the new ones, record them
mkdir -p "$PREFIX"
oldrec="$TMP/record.old"; : >"$oldrec"; [ -f "$RECORD" ] && cp "$RECORD" "$oldrec"
newrec="$TMP/record.new"
printf '# ultrafast-install 1 %s %s\n' "$REL_VERSION" "$PLATFORM" >"$newrec"
while IFS= read -r line; do
  case "$line" in "#"*|"") continue ;; esac
  comp="${line%%"$TAB"*}"; rest="${line#*"$TAB"}"; rel="${rest%%"$TAB"*}"
  case " $COMPONENTS " in
    *" $comp "*) if [ "$comp" != link ] && safe_rel "$rel"; then rm -f "$PREFIX/$rel"; fi ;;
    *) printf '%s\n' "$line" >>"$newrec" ;;
  esac
done <"$oldrec"
for comp in $COMPONENTS; do
  ( cd "$STAGE/$comp" && find . -type f | sed 's|^\./||' ) | while IFS= read -r rel; do
    safe_rel "$rel" || die "unsafe path $rel"
    mkdir -p "$PREFIX/$(dirname "$rel")"
    if [ -e "$PREFIX/$rel" ] && ! grep -qF "$rel" "$oldrec" 2>/dev/null; then
      say "WARNING: $rel exists and was not installed by this script: replaced"
    fi
    cp -p "$STAGE/$comp/$rel" "$PREFIX/$rel"
    printf '%s\t%s\t%s\n' "$comp" "$rel" "$(sha256_of "$PREFIX/$rel")" >>"$newrec"
  done
done
chmod +x "$PREFIX/bin/ultrafast" 2>/dev/null || true

# 3. PATH: a symlink in ~/.local/bin
linked=""
if [ "$NO_PATH" = 0 ] && [ -x "$PREFIX/bin/ultrafast" ]; then
  lb="$HOME/.local/bin"
  if mkdir -p "$lb" 2>/dev/null && { [ ! -e "$lb/ultrafast" ] || [ -L "$lb/ultrafast" ]; }; then
    ln -sf "$PREFIX/bin/ultrafast" "$lb/ultrafast"
    grep -q "^link$TAB$lb/ultrafast$TAB" "$newrec" || printf 'link\t%s\t-\n' "$lb/ultrafast" >>"$newrec"
    linked="$lb/ultrafast"
  else
    say "WARNING: $lb/ultrafast exists and is not a link: left alone"
  fi
fi
cp "$newrec" "$RECORD"

say ""
say "Installed UltrafastEngine $REL_VERSION ($PLATFORM) in $PREFIX"
say "  program : $PREFIX/bin/ultrafast"
if [ -n "$PLAN_PLUGINS" ]; then say "  plugins :$PLAN_PLUGINS (in $PREFIX/bin/plugins)"; else say "  plugins : none (add them with: sh install.sh --plugins ID ...)"; fi
if [ -n "$linked" ]; then
  say "  link    : $linked"
  case ":$PATH:" in *":$HOME/.local/bin:"*) ;; *) say "  note    : add $HOME/.local/bin to your PATH to run 'ultrafast' from anywhere" ;; esac
else
  say "  note    : run $PREFIX/bin/ultrafast, or add $PREFIX/bin to your PATH"
fi
say "Uninstall: sh install.sh --uninstall --prefix '$PREFIX'   (record: $RECORD)"
