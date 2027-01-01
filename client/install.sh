#!/bin/zsh
# Puts the last built app on every iPhone plugged into this Mac, such as a
# friend's. The first time, the phone asks to trust this Mac, and then needs
# Settings > Privacy & Security > Developer Mode turned on, which restarts it.
# With a free Apple account the app opens for 7 days; running this again renews it.
cd ${0:h}
[ -d Build/iOS/Unity-iPhone.xcodeproj ] || { echo "Build the app first."; exit 1; }
list=$(mktemp); xcrun devicectl list devices --json-output $list > /dev/null || exit 1
phones=(${(f)"$(python3 - $list <<'PY'
import json, sys
for d in json.load(open(sys.argv[1]))["result"]["devices"]:
    if d.get("hardwareProperties", {}).get("platform") == "iOS" and d.get("connectionProperties", {}).get("transportType") == "wired":
        print(d["hardwareProperties"]["udid"] + "|" + d["deviceProperties"].get("name", "iPhone"))
PY
)"}); rm $list
[ ${#phones} = 0 ] && { echo "No iPhone is plugged in, or it doesn't trust this Mac yet."; exit 1; }
# The same Apple team as the last build.
team=$(security cms -D -i Build/DerivedData/Build/Products/*-iphoneos/*.app/embedded.mobileprovision 2>/dev/null | plutil -extract TeamIdentifier.0 raw -)
failed=0
for phone in $phones; do
  id=${phone%%|*}; echo "${phone#*|}: signing"
  xcodebuild -project Build/iOS/Unity-iPhone.xcodeproj -scheme Unity-iPhone -configuration Release -destination "id=$id" -derivedDataPath Build/DerivedData \
    -allowProvisioningUpdates -allowProvisioningDeviceRegistration DEVELOPMENT_TEAM=$team CODE_SIGN_STYLE=Automatic CODE_SIGN_IDENTITY='Apple Development' build > Build/install.log 2>&1 \
    || { grep error: Build/install.log | sort -u | head -5; failed=1; continue; }
  xcrun devicectl device install app --device $id Build/DerivedData/Build/Products/*-iphoneos/*.app > Build/install.log 2>&1 \
    && echo "${phone#*|}: done" || { tail -4 Build/install.log; failed=1; }
done
exit $failed
