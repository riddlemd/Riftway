#!/bin/sh
# Builds BlazorSample's dev bundle in several variants and asserts the plists, signed entitlements and bundle files (macOS only).
# usage: eng/check-macos-bundle-info.sh [parent dir for the scratch dir]; the scratch dir is created and removed by the script.
set -u
cd "$(dirname "$0")/.."
P0=${1:-${TMPDIR:-/tmp}}
mkdir -p "$P0" || exit 1
S=$(mktemp -d "$P0/riftway-bundle-info.XXXXXX") || exit 1
trap 'rm -rf "$S"' EXIT
command -v dotnet > /dev/null 2>&1 || export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
FAIL=0
ok() { echo "PASS $1"; }
bad() { echo "FAIL $1"; FAIL=1; }
# eq <name> <expected> <actual>
eq() { if [ "$2" = "$3" ]; then ok "$1"; else bad "$1 (expected '$2', got '$3')"; fi; }
x() { plutil -extract "$2" raw "$1" 2>/dev/null; }          # x <plist> <escaped key path>
ent() { codesign -d --entitlements - --xml "$1" 2>/dev/null | plutil -extract "$2" raw - 2>/dev/null; }
AUDIO='com\.apple\.security\.device\.audio-input'
CAMERA='com\.apple\.security\.device\.camera'
JIT='com\.apple\.security\.cs\.allow-jit'
HELPER="Riftway.BlazorSample Helper"

cat > "$S/ext.plist" <<'E'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
  <key>NSCameraUsageDescription</key><string>from extend</string>
  <key>FromExtend</key><string>yes</string>
  <key>Both</key><string>extend</string>
</dict></plist>
E
cat > "$S/ext-helper.plist" <<'E'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict><key>HelperExt</key><string>hx</string></dict></plist>
E
printf 'icon-bytes' > "$S/App.icns"
printf 'icon-bytes' > "$S/A&B.icns"
printf 'png-bytes' > "$S/App.png"
cat > "$S/items.targets" <<E
<Project>
  <PropertyGroup>
    <RiftwayMacExtendInfo>$S/ext.plist</RiftwayMacExtendInfo>
    <RiftwayMacExtendHelperInfo>$S/ext-helper.plist</RiftwayMacExtendHelperInfo>
    <RiftwayMacIcon>$S/App.icns</RiftwayMacIcon>
  </PropertyGroup>
  <ItemGroup>
    <RiftwayMacInfo Include="NSMicrophoneUsageDescription" Value="Mic &amp; &quot;speech&quot; \$5 it's" />
    <RiftwayMacInfo Include="Both" Value="item" />
    <RiftwayMacInfo Include="Flag" Value="true" Type="bool" />
    <RiftwayMacInfo Include="Count" Value="7" Type="integer" />
    <RiftwayMacInfo Include="Raw" Value="&lt;array&gt;&lt;string&gt;a&lt;/string&gt;&lt;/array&gt;" Type="raw" />
    <RiftwayMacHelperInfo Include="HelperKey" Value="h" />
    <RiftwayMacEntitlement Include="com.apple.security.personal-information.location" />
    <RiftwayMacHelperEntitlement Include="com.apple.security.network.client" />
  </ItemGroup>
</Project>
E
# Values a shell, or MSBuild's property-function quoting, could mangle.
cat > "$S/special.targets" <<'E'
<Project>
  <ItemGroup>
    <RiftwayMacInfo Include="Tick`Key" Value="k" />
    <RiftwayMacInfo Include="V1" Value="Press ` to talk" />
    <RiftwayMacInfo Include="V2" Value="a``b" />
    <RiftwayMacInfo Include="V3" Value="it's" />
    <RiftwayMacInfo Include="V4" Value="say &quot;hi&quot;" />
    <RiftwayMacInfo Include="V5" Value="%24(touch PWNED)" />
    <RiftwayMacInfo Include="V6" Value="a;b" />
    <RiftwayMacInfo Include="V7" Value="a&amp;b" />
    <RiftwayMacInfo Include="V8" Value="a&lt;b" />
    <RiftwayMacInfo Include="V9" Value="café ☃" />
    <RiftwayMacInfo Include="V10" Value="x` ' ; touch PWNED ; #" />
    <RiftwayMacInfo Include="V11" Value="-5" />
    <RiftwayMacInfo Include="V12" Value="" />
    <RiftwayMacInfo Include="Dotted.Key" Value="dot" />
    <RiftwayMacHelperInfo Include="HV" Value="h` ' ; touch PWNED" />
    <RiftwayMacEntitlement Include="com.test.str" Value="it's `x` ; touch PWNED" />
    <RiftwayMacEntitlement Include="com.test.yes" Type="bool" Value="yEs" />
    <RiftwayMacEntitlement Include="com.test.no" Type="bool" Value="No" />
    <RiftwayMacEntitlement Include="com.test.int" Type="integer" Value="-3" />
    <RiftwayMacEntitlement Include="com.test.bare" />
    <RiftwayMacHelperEntitlement Include="com.test.hstr" Value="h`h" />
  </ItemGroup>
</Project>
E

# -o would put every referenced project's own bundle in the same folder, so the references are built once, up front.
dotnet build samples/Riftway.BlazorSample -p:NuGetAudit=false > "$S/refs.log" 2>&1 || { cat "$S/refs.log"; exit 1; }
try_build() { # try_build <out> [msbuild args]
  O=$1; shift
  dotnet build samples/Riftway.BlazorSample -p:NuGetAudit=false --no-dependencies -o "$O" -p:RiftwayMacBundle=true -p:RiftwayMacSignIdentity=- "$@" > "$O.log" 2>&1
}
build() { try_build "$@" || { bad "build $1 (log tail below)"; tail -30 "$1.log"; return 1; }; }
# expect_fail <name> <message fragment> <msbuild args>: the build must fail with that message
expect_fail() {
  N=$1; M=$2; shift 2
  if try_build "$S/f-$N" "$@"; then bad "$N: build succeeded"
  elif grep -Fq -- "$M" "$S/f-$N.log"; then ok "$N"
  else bad "$N: failed without '$M'"; tail -8 "$S/f-$N.log"; fi
}
tgt() { printf '<Project>\n%s\n</Project>\n' "$2" > "$S/$1.targets"; }

# 1. defaults only
build "$S/def" || exit 1
A="$S/def/Riftway.BlazorSample.app"
eq "default mic string" "This app needs access to the microphone" "$(x "$A/Contents/Info.plist" NSMicrophoneUsageDescription)"
eq "default camera string" "This app needs access to the camera" "$(x "$A/Contents/Info.plist" NSCameraUsageDescription)"
eq "default audio capture string" "This app needs access to audio capture" "$(x "$A/Contents/Info.plist" NSAudioCaptureUsageDescription)"
eq "default bluetooth always" "This app needs access to Bluetooth" "$(x "$A/Contents/Info.plist" NSBluetoothAlwaysUsageDescription)"
eq "default bluetooth peripheral" "This app needs access to Bluetooth" "$(x "$A/Contents/Info.plist" NSBluetoothPeripheralUsageDescription)"
eq "default no icon key" "" "$(x "$A/Contents/Info.plist" CFBundleIconFile)"
eq "default main audio-input" "true" "$(ent "$A" "$AUDIO")"
eq "default main camera" "true" "$(ent "$A" "$CAMERA")"
eq "default main keeps jit" "true" "$(ent "$A" "$JIT")"
eq "default plain helper audio-input" "true" "$(ent "$A/Contents/Frameworks/$HELPER.app" "$AUDIO")"
eq "default plain helper camera" "true" "$(ent "$A/Contents/Frameworks/$HELPER.app" "$CAMERA")"
eq "default plain helper keeps jit" "true" "$(ent "$A/Contents/Frameworks/$HELPER.app" "$JIT")"
for h in " (GPU)" " (Renderer)" " (Alerts)" " (Plugin)"; do
  H="$A/Contents/Frameworks/$HELPER$h.app"
  eq "default helper$h no audio-input" "" "$(ent "$H" "$AUDIO")"
  eq "default helper$h no camera" "" "$(ent "$H" "$CAMERA")"
  eq "default helper$h keeps jit" "true" "$(ent "$H" "$JIT")"
done
codesign --verify --strict --deep "$A" 2>&1 && ok "default bundle verifies" || bad "default bundle verifies"

# 2. items + extend + icon; a second build must leave the plist untouched
build "$S/cus" -p:CustomAfterMicrosoftCommonTargets="$S/items.targets"
A="$S/cus/Riftway.BlazorSample.app"; P="$A/Contents/Info.plist"
eq "item replaces default (string, escaping)" "Mic & \"speech\" \$5 it's" "$(x "$P" NSMicrophoneUsageDescription)"
eq "no duplicate keys" "1" "$(grep -c '<key>NSMicrophoneUsageDescription</key>' "$P")"
eq "extend overrides default" "from extend" "$(x "$P" NSCameraUsageDescription)"
eq "extend adds key" "yes" "$(x "$P" FromExtend)"
eq "item overrides extend" "item" "$(x "$P" Both)"
eq "bool item" "bool true" "$(plutil -type Flag "$P") $(x "$P" Flag)"
eq "integer item" "integer 7" "$(plutil -type Count "$P") $(x "$P" Count)"
eq "raw item" "array a" "$(plutil -type Raw "$P") $(x "$P" Raw.0)"
eq "icon key" "App.icns" "$(x "$P" CFBundleIconFile)"
eq "icon copied" "icon-bytes" "$(cat "$A/Contents/Resources/App.icns")"
eq "core key survives extend" "Riftway.BlazorSample" "$(x "$P" CFBundleExecutable)"
HP="$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist"
eq "helper item" "h" "$(x "$HP" HelperKey)"
eq "helper extend" "hx" "$(x "$HP" HelperExt)"
eq "helper keeps LSUIElement" "1" "$(x "$HP" LSUIElement)"
eq "helper has no usage string" "" "$(x "$HP" NSMicrophoneUsageDescription)"
eq "main entitlement item" "true" "$(ent "$A" 'com\.apple\.security\.personal-information\.location')"
eq "helper entitlement item on GPU helper" "true" "$(ent "$A/Contents/Frameworks/$HELPER (GPU).app" 'com\.apple\.security\.network\.client')"
eq "helper entitlement item on plain helper" "true" "$(ent "$A/Contents/Frameworks/$HELPER.app" 'com\.apple\.security\.network\.client')"
eq "helper entitlement item not on main" "" "$(ent "$A" 'com\.apple\.security\.network\.client')"
build "$S/cus" -p:CustomAfterMicrosoftCommonTargets="$S/items.targets"
M2=$(stat -f %m "$P")
build "$S/cus" -p:CustomAfterMicrosoftCommonTargets="$S/items.targets"
eq "unchanged plist keeps mtime" "$M2" "$(stat -f %m "$P")"
build "$S/cus"
eq "removed icon: key gone" "" "$(x "$P" CFBundleIconFile)"
eq "removed extend: key gone" "" "$(x "$P" FromExtend)"

# 2b. values that must round-trip exactly, and never reach a shell
build "$S/spc" -p:CustomAfterMicrosoftCommonTargets="$S/special.targets"
A="$S/spc/Riftway.BlazorSample.app"; P="$A/Contents/Info.plist"
eq "special: backtick key" "k" "$(x "$P" 'Tick`Key')"
eq "special: one backtick" 'Press ` to talk' "$(x "$P" V1)"
eq "special: two backticks" 'a``b' "$(x "$P" V2)"
eq "special: single quote" "it's" "$(x "$P" V3)"
eq "special: double quote" 'say "hi"' "$(x "$P" V4)"
eq "special: command substitution" '$(touch PWNED)' "$(x "$P" V5)"
eq "special: semicolon" 'a;b' "$(x "$P" V6)"
eq "special: ampersand" 'a&b' "$(x "$P" V7)"
eq "special: less-than" 'a<b' "$(x "$P" V8)"
eq "special: non-ASCII" 'café ☃' "$(x "$P" V9)"
eq "special: injection attempt" "x\` ' ; touch PWNED ; #" "$(x "$P" V10)"
eq "special: value starting with a dash" "-5" "$(x "$P" V11)"
eq "special: empty value is an empty string" "string|" "$(plutil -type V12 "$P" 2>&1)|$(x "$P" V12)"
eq "special: dotted key is one key" "dot" "$(x "$P" 'Dotted\.Key')"
eq "special: helper value" "h\` ' ; touch PWNED" "$(x "$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist" HV)"
eq "special: string entitlement" "it's \`x\` ; touch PWNED" "$(ent "$A" 'com\.test\.str')"
eq "entitlement Type=bool YES" "true" "$(ent "$A" 'com\.test\.yes')"
eq "entitlement Type=bool No" "false" "$(ent "$A" 'com\.test\.no')"
eq "entitlement Type=integer" "-3" "$(ent "$A" 'com\.test\.int')"
eq "entitlement without Value is true" "true" "$(ent "$A" 'com\.test\.bare')"
eq "special: helper entitlement string" 'h`h' "$(ent "$A/Contents/Frameworks/$HELPER (Renderer).app" 'com\.test\.hstr')"
# (the plist steps run in the project directory; their work files sit under obj/, deeper than a shallow search reaches)
if [ -n "$(find . -maxdepth 3 -name PWNED -not -path './artifacts/*' 2>/dev/null; find "$S" samples/Riftway.BlazorSample/obj -name PWNED 2>/dev/null)" ]; then bad "an injected command ran (PWNED exists)"; else ok "no injected command ran"; fi

# 2c. an intermediate path with a space
# (set from a targets file, so only the sample moves: a command-line value would also point it at its references' ref assemblies)
tgt space "<Import Project=\"$S/items.targets\" /><PropertyGroup><IntermediateOutputPath>$S/o b/</IntermediateOutputPath></PropertyGroup>"
build "$S/sp" -p:CustomAfterMicrosoftCommonTargets="$S/space.targets"
A="$S/sp/Riftway.BlazorSample.app"
eq "space in obj dir: extend merged" "yes" "$(x "$A/Contents/Info.plist" FromExtend)"
eq "space in obj dir: helper extend merged" "hx" "$(x "$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist" HelperExt)"
eq "space in obj dir: default survives" "Riftway.BlazorSample" "$(x "$A/Contents/Info.plist" CFBundleExecutable)"

# 2d. the icon name wins over CFBundleIconFile from the extend file or an item; the extension may be upper case
cat > "$S/ext-icon.plist" <<'E'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict><key>CFBundleIconFile</key><string>Other.icns</string></dict></plist>
E
tgt iconwin "<PropertyGroup><RiftwayMacIcon>$S/App.icns</RiftwayMacIcon><RiftwayMacExtendInfo>$S/ext-icon.plist</RiftwayMacExtendInfo></PropertyGroup>"
build "$S/icw" -p:CustomAfterMicrosoftCommonTargets="$S/iconwin.targets"
eq "icon name overrides the extend file's CFBundleIconFile" "App.icns" "$(x "$S/icw/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleIconFile)"
tgt iconitem "<Import Project=\"$S/iconwin.targets\" /><ItemGroup><RiftwayMacInfo Include=\"CFBundleIconFile\" Value=\"Item.icns\" /></ItemGroup>"
build "$S/ici" -p:CustomAfterMicrosoftCommonTargets="$S/iconitem.targets"
eq "icon name overrides an item's CFBundleIconFile" "App.icns" "$(x "$S/ici/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleIconFile)"
printf 'icon-bytes' > "$S/Up.ICNS"
tgt iconup "<PropertyGroup><RiftwayMacIcon>$S/Up.ICNS</RiftwayMacIcon></PropertyGroup>"
build "$S/icu" -p:CustomAfterMicrosoftCommonTargets="$S/iconup.targets"
eq "upper-case .ICNS accepted" "Up.ICNS" "$(x "$S/icu/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleIconFile)"

# 2e. core keys can't be overridden; the build warns naming the key
cat > "$S/ext-core.plist" <<'E'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>evil.id</string>
  <key>CFBundleExecutable</key><string>evil</string>
  <key>CFBundlePackageType</key><string>XXXX</string>
</dict></plist>
E
cat > "$S/ext-core-helper.plist" <<'E'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>evil.helper</string>
  <key>CFBundleExecutable</key><string>evilh</string>
  <key>CFBundlePackageType</key><string>XXXX</string>
</dict></plist>
E
tgt core "<PropertyGroup><RiftwayMacExtendInfo>$S/ext-core.plist</RiftwayMacExtendInfo><RiftwayMacExtendHelperInfo>$S/ext-core-helper.plist</RiftwayMacExtendHelperInfo></PropertyGroup><ItemGroup><RiftwayMacInfo Include=\"CFBundleDisplayName\" Value=\"Shown\" /><RiftwayMacInfo Include=\"CFBundleName\" Value=\"Named\" /><RiftwayMacHelperInfo Include=\"CFBundleIdentifier\" Value=\"evil.item\" /></ItemGroup>"
build "$S/cor" -p:CustomAfterMicrosoftCommonTargets="$S/core.targets"
A="$S/cor/Riftway.BlazorSample.app"; P="$A/Contents/Info.plist"; HP="$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist"
eq "core: extend can't change CFBundleIdentifier" "dev.riftway.riftway.blazorsample" "$(x "$P" CFBundleIdentifier)"
eq "core: extend can't change CFBundleExecutable" "Riftway.BlazorSample" "$(x "$P" CFBundleExecutable)"
eq "core: extend can't change CFBundlePackageType" "APPL" "$(x "$P" CFBundlePackageType)"
eq "core: CFBundleDisplayName item applies" "Shown" "$(x "$P" CFBundleDisplayName)"
eq "core: CFBundleName item applies" "Named" "$(x "$P" CFBundleName)"
eq "core: helper identifier kept" "dev.riftway.riftway.blazorsample.helper.gpu" "$(x "$HP" CFBundleIdentifier)"
eq "core: helper executable kept" "$HELPER (GPU)" "$(x "$HP" CFBundleExecutable)"
eq "core: helper package type kept" "APPL" "$(x "$HP" CFBundlePackageType)"
eq "core: plain helper identifier kept" "dev.riftway.riftway.blazorsample.helper" "$(x "$A/Contents/Frameworks/$HELPER.app/Contents/Info.plist" CFBundleIdentifier)"
grep -F "warning" "$S/cor.log" | grep -F "CFBundleIdentifier" | grep -Fq "RiftwayMacBundleId" && ok "core: warning names CFBundleIdentifier" || bad "core: warning names CFBundleIdentifier"
grep -F "warning" "$S/cor.log" | grep -Fq "CFBundleExecutable" && ok "core: warning names CFBundleExecutable" || bad "core: warning names CFBundleExecutable"
grep -F "warning" "$S/cor.log" | grep -Fq "CFBundlePackageType" && ok "core: warning names CFBundlePackageType" || bad "core: warning names CFBundlePackageType"
tgt coreitem '<ItemGroup><RiftwayMacInfo Include="CFBundleExecutable" Value="evil" /></ItemGroup>'
build "$S/cori" -p:CustomAfterMicrosoftCommonTargets="$S/coreitem.targets"
eq "core: item can't change CFBundleExecutable" "Riftway.BlazorSample" "$(x "$S/cori/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleExecutable)"
grep -F "warning" "$S/cori.log" | grep -Fq "RiftwayMacInfo item 'CFBundleExecutable'" && ok "core: item warning names the item" || bad "core: item warning names the item"

# 2f. paths with shell metacharacters reach the scripts as data
D="$S/ex \$HOME tend"; mkdir -p "$D"
cp "$S/ext.plist" "$D/ext.plist"; cp "$S/ext-helper.plist" "$D/ext-helper.plist"
D2="$S/en \$HOME ts"; mkdir -p "$D2"
cp src/Riftway/buildTransitive/Riftway.mac.entitlements "$D2/main.entitlements"; cp src/Riftway/buildTransitive/Riftway.mac.helper.entitlements "$D2/helper.entitlements"
tgt dollar "<PropertyGroup><RiftwayMacExtendInfo>$D/ext.plist</RiftwayMacExtendInfo><RiftwayMacExtendHelperInfo>$D/ext-helper.plist</RiftwayMacExtendHelperInfo><IntermediateOutputPath>$S/o \$HOME b/</IntermediateOutputPath></PropertyGroup>"
build "$S/dol" -p:CustomAfterMicrosoftCommonTargets="$S/dollar.targets"
A="$S/dol/Riftway.BlazorSample.app"
eq "dollar in extend path: extend merged" "yes" "$(x "$A/Contents/Info.plist" FromExtend)"
eq "dollar in helper extend path: merged" "hx" "$(x "$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist" HelperExt)"
eq "dollar in intermediate path: default survives" "Riftway.BlazorSample" "$(x "$A/Contents/Info.plist" CFBundleExecutable)"
build "$S/dole" -p:RiftwayMacEntitlements="$D2/main.entitlements" -p:RiftwayMacHelperEntitlements="$D2/helper.entitlements"
A="$S/dole/Riftway.BlazorSample.app"
eq "dollar in entitlements path: main signed with the file" "true" "$(ent "$A" "$JIT")"
eq "dollar in helper entitlements path: helper signed with the file" "true" "$(ent "$A/Contents/Frameworks/$HELPER (GPU).app" "$JIT")"

# 2g. a semicolon in a path (MSBuild text spells it %3B) must reach the scripts whole
D="$S/ex;tend"; mkdir -p "$D"; cp "$S/ext.plist" "$D/ext.plist"
mkdir -p "$S/ic;on"; printf 'icon-bytes' > "$S/ic;on/Semi.icns"
tgt semi "<PropertyGroup><RiftwayMacExtendInfo>$S/ex%3Btend/ext.plist</RiftwayMacExtendInfo><RiftwayMacIcon>$S/ic%3Bon/Semi.icns</RiftwayMacIcon><IntermediateOutputPath>$S/o%3Bb/</IntermediateOutputPath></PropertyGroup>"
build "$S/sem" -p:CustomAfterMicrosoftCommonTargets="$S/semi.targets"
A="$S/sem/Riftway.BlazorSample.app"
eq "semicolon in extend path: extend merged" "yes" "$(x "$A/Contents/Info.plist" FromExtend)"
eq "semicolon in icon path: key" "Semi.icns" "$(x "$A/Contents/Info.plist" CFBundleIconFile)"
eq "semicolon in icon path: copied" "icon-bytes" "$(cat "$A/Contents/Resources/Semi.icns")"
printf 'icon-bytes' > "$S/ic;on/Se;mi.icns"; cp "$S/ext.plist" "$D/ex;t.plist"
tgt semif "<PropertyGroup><RiftwayMacExtendInfo>$S/ex%3Btend/ex%3Bt.plist</RiftwayMacExtendInfo><RiftwayMacIcon>$S/ic%3Bon/Se%3Bmi.icns</RiftwayMacIcon></PropertyGroup>"
build "$S/semf" -p:CustomAfterMicrosoftCommonTargets="$S/semif.targets"
eq "semicolon in extend file name: merged" "yes" "$(x "$S/semf/Riftway.BlazorSample.app/Contents/Info.plist" FromExtend)"
eq "semicolon in icon file name: key" "Se;mi.icns" "$(x "$S/semf/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleIconFile)"
eq "semicolon in icon file name: copied" "icon-bytes" "$(cat "$S/semf/Riftway.BlazorSample.app/Contents/Resources/Se;mi.icns")"
eq "semicolon in intermediate path: work dir used" "1" "$([ -f "$S/o;b/riftway-mac/main.plist" ] && echo 1)"

# 2h. an output directory with a space and a $ (the shell must not expand it); ad-hoc signed
OD="$S/o \$HOME ut"
build "$OD"
eq "dollar in output dir: bundle produced there" "Riftway.BlazorSample" "$(x "$OD/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleExecutable)"
codesign --verify --strict --deep "$OD/Riftway.BlazorSample.app" 2>&1 && ok "dollar in output dir: bundle verifies" || bad "dollar in output dir: bundle verifies"
eq "dollar in output dir: nothing under the expanded path" "" "$(ls -d "$S/o $HOME"* 2>/dev/null)"

# 3. auto entitlements off, and an explicit entitlements file wins
build "$S/off" -p:RiftwayMacAutoEntitlements=false
A="$S/off/Riftway.BlazorSample.app"
eq "auto off: main no audio-input" "" "$(ent "$A" "$AUDIO")"
eq "auto off: main keeps jit" "true" "$(ent "$A" "$JIT")"
eq "auto off: plain helper no camera" "" "$(ent "$A/Contents/Frameworks/$HELPER.app" "$CAMERA")"
eq "auto off: plain helper keeps jit" "true" "$(ent "$A/Contents/Frameworks/$HELPER.app" "$JIT")"
build "$S/offci" -p:RiftwayMacAutoEntitlements=FALSE
A="$S/offci/Riftway.BlazorSample.app"
eq "auto off is case-insensitive" "" "$(ent "$A" "$AUDIO")"
eq "auto off is case-insensitive: jit control" "true" "$(ent "$A" "$JIT")"
cp src/Riftway/buildTransitive/Riftway.mac.entitlements "$S/mine.entitlements"
build "$S/own" -p:RiftwayMacEntitlements="$S/mine.entitlements" -p:CustomAfterMicrosoftCommonTargets="$S/items.targets"
A="$S/own/Riftway.BlazorSample.app"
eq "explicit file wins: no audio-input" "" "$(ent "$A" "$AUDIO")"
eq "explicit file wins: no item entitlement" "" "$(ent "$A" 'com\.apple\.security\.personal-information\.location')"
eq "explicit file wins: its own entitlements apply" "true" "$(ent "$A" "$JIT")"
eq "explicit main file leaves the plain helper generated" "true" "$(ent "$A/Contents/Frameworks/$HELPER.app" "$AUDIO")"
grep -F "warning" "$S/own.log" | grep -Fq "RiftwayMacEntitlement items are ignored" && ok "explicit file: ignored items warn" || bad "explicit file: ignored items warn"
eq "explicit main file leaves the GPU helper without device entitlements" "" "$(ent "$A/Contents/Frameworks/$HELPER (GPU).app" "$AUDIO")"

tgt ownh '<ItemGroup><RiftwayMacHelperEntitlement Include="com.test.ignored" /></ItemGroup>'
build "$S/ownh" -p:RiftwayMacHelperEntitlements="$S/mine.entitlements" -p:CustomAfterMicrosoftCommonTargets="$S/ownh.targets"
grep -F "warning" "$S/ownh.log" | grep -Fq "RiftwayMacHelperEntitlement items are ignored" && ok "explicit helper file: ignored items warn" || bad "explicit helper file: ignored items warn"

# 4. unsigned bundle
build "$S/uns" -p:RiftwayMacSignIdentity=
eq "unsigned bundle has plist" "This app needs access to the microphone" "$(x "$S/uns/Riftway.BlazorSample.app/Contents/Info.plist" NSMicrophoneUsageDescription)"

# 5. icon file names are XML-escaped
tgt iconamp "<PropertyGroup><RiftwayMacIcon>$S/A&amp;B.icns</RiftwayMacIcon></PropertyGroup>"
build "$S/ico" -p:CustomAfterMicrosoftCommonTargets="$S/iconamp.targets"
eq "icon name with an ampersand" "A&B.icns" "$(x "$S/ico/Riftway.BlazorSample.app/Contents/Info.plist" CFBundleIconFile)"
eq "icon with an ampersand copied" "icon-bytes" "$(cat "$S/ico/Riftway.BlazorSample.app/Contents/Resources/A&B.icns")"

# 6. bad input fails the build with a message naming the item
tgt badbool '<ItemGroup><RiftwayMacInfo Include="BadBool" Value="abc" Type="bool" /></ItemGroup>'
expect_fail "bool abc" "RiftwayMacInfo item 'BadBool': Type=bool needs a Value of true, false, YES or NO, not 'abc'" -p:CustomAfterMicrosoftCommonTargets="$S/badbool.targets"
tgt badint '<ItemGroup><RiftwayMacInfo Include="BadInt" Value="abc" Type="integer" /></ItemGroup>'
expect_fail "integer abc" "RiftwayMacInfo item 'BadInt': Type=integer needs a whole number as Value, not 'abc'" -p:CustomAfterMicrosoftCommonTargets="$S/badint.targets"
tgt badtype '<ItemGroup><RiftwayMacInfo Include="BadType" Value="1" Type="number" /></ItemGroup>'
expect_fail "unknown Type" "RiftwayMacInfo item 'BadType': Type 'number' must be string, bool, integer or raw" -p:CustomAfterMicrosoftCommonTargets="$S/badtype.targets"
tgt badhbool '<ItemGroup><RiftwayMacHelperInfo Include="HBool" Value="2" Type="bool" /></ItemGroup>'
expect_fail "helper bool 2" "RiftwayMacHelperInfo item 'HBool': Type=bool" -p:CustomAfterMicrosoftCommonTargets="$S/badhbool.targets"
tgt badebool '<ItemGroup><RiftwayMacEntitlement Include="com.test.bad" Value="maybe" Type="bool" /></ItemGroup>'
expect_fail "entitlement bool maybe" "RiftwayMacEntitlement item 'com.test.bad': Type=bool" -p:CustomAfterMicrosoftCommonTargets="$S/badebool.targets"
tgt badetype '<ItemGroup><RiftwayMacHelperEntitlement Include="com.test.bad" Type="flag" /></ItemGroup>'
expect_fail "entitlement unknown Type" "RiftwayMacHelperEntitlement item 'com.test.bad': Type 'flag' must be" -p:CustomAfterMicrosoftCommonTargets="$S/badetype.targets"
tgt badtab '<ItemGroup><RiftwayMacInfo Include="Tabbed" Value="a%09b" /></ItemGroup>'
expect_fail "tab in value" "RiftwayMacInfo item 'Tabbed': the key and value may not contain a tab or a newline" -p:CustomAfterMicrosoftCommonTargets="$S/badtab.targets"
tgt badnl '<ItemGroup><RiftwayMacInfo Include="Lines" Value="a%0Ab" /></ItemGroup>'
expect_fail "newline in value" "RiftwayMacInfo item 'Lines': the key and value may not contain a tab or a newline" -p:CustomAfterMicrosoftCommonTargets="$S/badnl.targets"
tgt rawempty '<ItemGroup><RiftwayMacInfo Include="EmptyRaw" Value="" Type="raw" /></ItemGroup>'
expect_fail "raw empty" "RiftwayMacInfo item 'EmptyRaw': Type=raw" -p:CustomAfterMicrosoftCommonTargets="$S/rawempty.targets"
tgt rawbad '<ItemGroup><RiftwayMacHelperInfo Include="BadRaw" Value="&lt;array&gt;" Type="raw" /></ItemGroup>'
expect_fail "raw invalid" "RiftwayMacHelperInfo item 'BadRaw': Type=raw" -p:CustomAfterMicrosoftCommonTargets="$S/rawbad.targets"
expect_fail "missing extend file" "RiftwayMacExtendInfo file not found" -p:RiftwayMacExtendInfo="$S/nope.plist"
expect_fail "missing helper extend file" "RiftwayMacExtendHelperInfo file not found" -p:RiftwayMacExtendHelperInfo="$S/nope.plist"
expect_fail "missing icon" "RiftwayMacIcon file not found" -p:RiftwayMacIcon="$S/nope.icns"
expect_fail "icon not .icns" "RiftwayMacIcon must be an .icns file" -p:RiftwayMacIcon="$S/App.png"

# 7. non-macOS host, forced with an internal property: simulates the MSBuild path only
build "$S/lin" -p:_RiftwayMacTools=false -p:CustomAfterMicrosoftCommonTargets="$S/items.targets"
A="$S/lin/Riftway.BlazorSample.app"
eq "non-macOS: default plist written" "This app needs access to the microphone" "$(x "$A/Contents/Info.plist" NSMicrophoneUsageDescription)"
eq "non-macOS: item not applied" "" "$(x "$A/Contents/Info.plist" Flag)"
eq "non-macOS: extend not merged" "" "$(x "$A/Contents/Info.plist" FromExtend)"
eq "non-macOS: helper plist written" "1" "$(x "$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist" LSUIElement)"
grep -Fq "need a macOS host" "$S/lin.log" && ok "non-macOS: warning" || bad "non-macOS: warning"

# 8. RiftwayMacBundleName set after Riftway.targets is imported (a consumer's Directory.Build.targets): build and publish
tgt late '<PropertyGroup><RiftwayMacBundleName>Named Late</RiftwayMacBundleName></PropertyGroup>'
late_checks() { # late_checks <label> <app>
  A=$2; HN="Named Late Helper"
  eq "$1: plist executable" "Named Late" "$(x "$A/Contents/Info.plist" CFBundleExecutable)"
  [ -x "$A/Contents/MacOS/Named Late" ] && ok "$1: executable exists" || bad "$1: executable exists"
  [ ! -e "$A/Contents/MacOS/Riftway.BlazorSample" ] && ok "$1: no executable under the assembly name" || bad "$1: no executable under the assembly name"
  for h in "" " (GPU)" " (Renderer)" " (Alerts)" " (Plugin)"; do
    [ -x "$A/Contents/Frameworks/$HN$h.app/Contents/MacOS/$HN$h" ] && ok "$1: helper$h executable" || bad "$1: helper$h executable"
    eq "$1: helper$h plist executable" "$HN$h" "$(x "$A/Contents/Frameworks/$HN$h.app/Contents/Info.plist" CFBundleExecutable)"
  done
  codesign --verify --strict --deep "$A" 2>&1 && ok "$1: verifies" || bad "$1: verifies"
}
# (the dev-bundle form with a late name fails the same way on unchanged HEAD: docs/mac-todo.md)
if dotnet publish samples/Riftway.BlazorSample -r osx-arm64 -c Release --self-contained -o "$S/lpub" -p:NuGetAudit=false -p:RiftwayMacBundle=true -p:RiftwayMacSignIdentity=- -p:CustomAfterDirectoryBuildTargets="$S/late.targets" > "$S/lpub.log" 2>&1
then late_checks "late name, publish" "$S/lpub/Named Late.app"; else bad "late name, publish (log tail below)"; tail -30 "$S/lpub.log"; fi

# 9. RIFTWAY_ICON and CDPATH in the build's own environment must not reach the plist steps
mkdir -p "$S/cdp/obj/Debug/net10.0/riftway-mac"
export RIFTWAY_ICON=Env.icns CDPATH="$S/cdp"
build "$S/env" -p:CustomAfterMicrosoftCommonTargets="$S/items.targets"
unset RIFTWAY_ICON CDPATH
A="$S/env/Riftway.BlazorSample.app"
eq "env RIFTWAY_ICON: main icon is the property's" "App.icns" "$(x "$A/Contents/Info.plist" CFBundleIconFile)"
for h in "" " (GPU)" " (Renderer)" " (Alerts)" " (Plugin)"; do
  eq "env RIFTWAY_ICON: helper$h has no icon key" "" "$(x "$A/Contents/Frameworks/$HELPER$h.app/Contents/Info.plist" CFBundleIconFile)"
done
eq "CDPATH: extend merged" "yes" "$(x "$A/Contents/Info.plist" FromExtend)"
eq "CDPATH: helper extend merged" "hx" "$(x "$A/Contents/Frameworks/$HELPER (GPU).app/Contents/Info.plist" HelperExt)"

[ $FAIL = 0 ] && echo "ALL PASS" || { echo "SOME FAILED"; exit 1; }
