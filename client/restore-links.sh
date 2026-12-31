#!/bin/zsh
# Unity drops symbolic links from packages, which breaks the signatures on
# Mapbox's libraries. Put the standard framework links back in an exported
# Xcode project, then check that Mapbox's own signature passes.
set -e
setopt null_glob
for x in "$1"/Frameworks/com.mapbox.sdk/Runtime/Mapbox/BaseModule/Plugins/iOS/*.xcframework; do
  find "$x" -name '*.meta' -delete
  for f in "$x"/*/*.framework; do
    [ -d "$f/Versions/A" ] || continue
    ln -sfn A "$f/Versions/Current"
    for item in "$f"/Versions/A/*; do
      n=${item:t}; [ "$n" = _CodeSignature ] || ln -sfn "Versions/Current/$n" "$f/$n"
    done
  done
  codesign --verify --strict -R='anchor apple generic and certificate leaf[subject.OU] = "GJZR2MEM28"' "$x"
  echo "signature ok: ${x:t}"
done
