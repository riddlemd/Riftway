#!/bin/sh
# Plist and entitlement steps of Riftway.targets (macOS host only). Item values arrive as data lines, never as shell
# text; a line is: <plutil flag> TAB k<key> TAB v<value> TAB ".". File paths arrive in RIFTWAY_* variables, for the same reason.
#   check  (RIFTWAY_OPS, RIFTWAY_ITEM)
#   plist  (RIFTWAY_WORK, RIFTWAY_STEM, RIFTWAY_EXT or empty, RIFTWAY_OPS, RIFTWAY_ITEM, RIFTWAY_DEST, RIFTWAY_ICON or empty)
#   ent    <auto true|false> <device true|false>  (RIFTWAY_TEMPLATE, RIFTWAY_OUT, RIFTWAY_APP_PLIST, RIFTWAY_OPS, RIFTWAY_ITEM)
set -eu
tab=$(printf '\t')
die() { printf 'Riftway.mac.plist.sh : error RIFTWAYMAC01: %s\n' "$1"; exit 1; }
warn() { printf 'Riftway.mac.plist.sh : warning RIFTWAYMAC02: %s\n' "$1"; }
abs() { (CDPATH= cd -- "$(dirname "$1")" && printf '%s/%s' "$(pwd)" "$(basename "$1")"); }
# The bundle breaks if these change (the executable isn't found, the helpers' identifiers stop matching).
core="CFBundleExecutable CFBundleIdentifier CFBundlePackageType"
hint="Riftway sets it (set the bundle id with the RiftwayMacBundleId property)"

# apply <plist, or "" to only validate> <warn|quiet>
apply() {
  while IFS="$tab" read -r flag key val end; do
    [ -n "$flag" ] || continue
    key=${key#k}; val=${val#v}
    [ "$end" = . ] || die "$RIFTWAY_ITEM item '$key': the key and value may not contain a tab or a newline."
    case $flag in
      -bool)
        case $(printf %s "$val" | tr '[:upper:]' '[:lower:]') in
          true|yes) val=true ;;
          false|no) val=false ;;
          *) die "$RIFTWAY_ITEM item '$key': Type=bool needs a Value of true, false, YES or NO, not '$val'." ;;
        esac ;;
      -integer)
        printf %s "$val" | grep -Eq '^-?[0-9]+$' || die "$RIFTWAY_ITEM item '$key': Type=integer needs a whole number as Value, not '$val'." ;;
      -xml)
        printf '<?xml version="1.0" encoding="UTF-8"?>\n<plist version="1.0"><dict><key>k</key>%s</dict></plist>\n' "$val" | plutil -lint - > /dev/null 2>&1 \
          || die "$RIFTWAY_ITEM item '$key': Type=raw needs one plist XML value such as <array>...</array>, not '$val'." ;;
    esac
    [ -z "$1" ] || plutil -replace "$(printf %s "$key" | sed 's/[.]/\\./g')" "$flag" "$val" "$1" < /dev/null
    if [ -n "$1" ] && [ "$2" = warn ]; then
      case " $core " in *" $key "*) warn "$RIFTWAY_ITEM item '$key' is ignored: $hint." ;; esac
    fi
  done < "$RIFTWAY_OPS"
}

cmd=$1; shift
case $cmd in
  check) apply "" quiet ;;
  plist)
    ext=${RIFTWAY_EXT:-}; [ -z "$ext" ] || ext=$(abs "$ext")
    RIFTWAY_OPS=$(abs "$RIFTWAY_OPS"); dest=$(abs "$RIFTWAY_DEST"); stem=$RIFTWAY_STEM
    CDPATH= cd -- "$RIFTWAY_WORK"
    # The five helper plists repeat each other's warnings, so only the first of them warns.
    w=quiet; case $stem in main|helper-main) w=warn ;; esac
    # PlistBuddy splits its -c text on spaces, so the merge names a bare file in the work dir.
    if [ -n "$ext" ]; then
      for k in $core; do
        if [ "$w" = warn ] && plutil -extract "$k" raw "$ext" > /dev/null 2>&1; then
          warn "RiftwayMacExtend${RIFTWAY_ITEM#RiftwayMac}: '$k' in the extend file is ignored: $hint."
        fi
      done
      plutil -convert xml1 -o "$stem.plist" "$ext"
      /usr/libexec/PlistBuddy -c "Merge $stem.base.plist" "$stem.plist" > /dev/null
    else
      cp "$stem.base.plist" "$stem.plist"
    fi
    apply "$stem.plist" "$w"
    for k in $core; do plutil -replace "$k" -string "$(plutil -extract "$k" raw "$stem.base.plist")" "$stem.plist"; done
    # The icon is copied under its own name, so the key names exactly that.
    [ -z "${RIFTWAY_ICON:-}" ] || plutil -replace CFBundleIconFile -string "$RIFTWAY_ICON" "$stem.plist"
    plutil -lint "$stem.plist" > /dev/null
    # An unchanged plist keeps its mtime, so an incremental build doesn't re-sign for nothing.
    cmp -s "$stem.plist" "$dest" || cp "$stem.plist" "$dest" ;;
  ent)
    RIFTWAY_OPS=$(abs "$RIFTWAY_OPS"); out=$(abs "$RIFTWAY_OUT")
    cp "$RIFTWAY_TEMPLATE" "$out"; chmod u+w "$out"
    if [ "$1" = true ] && [ "$2" = true ]; then
      if plutil -extract NSMicrophoneUsageDescription raw "$RIFTWAY_APP_PLIST" > /dev/null 2>&1 || plutil -extract NSAudioCaptureUsageDescription raw "$RIFTWAY_APP_PLIST" > /dev/null 2>&1; then
        plutil -replace 'com\.apple\.security\.device\.audio-input' -bool true "$out"
      fi
      if plutil -extract NSCameraUsageDescription raw "$RIFTWAY_APP_PLIST" > /dev/null 2>&1; then
        plutil -replace 'com\.apple\.security\.device\.camera' -bool true "$out"
      fi
    fi
    apply "$out" quiet ;;
  *) die "unknown command '$cmd'" ;;
esac
