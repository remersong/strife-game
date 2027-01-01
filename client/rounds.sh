#!/bin/zsh
# Checks the practice battle's rules, then plays many battles between computer
# rivals to see how different ways of playing do.
# Usage: rounds.sh [battles] [Rule=value ...], for example: rounds.sh 200 Shelter=1.5
set -e
cd ${0:h}; mkdir -p Build
unity=(/Applications/Unity/Hub/Editor/$(sed -n 's/m_EditorVersion: //p' ProjectSettings/ProjectVersion.txt)/Unity.app/Contents/Resources/Scripting)
mono=$unity/MonoBleedingEdge; lib=$mono/lib/mono/4.8-api
$unity/NetCoreRuntime/dotnet $unity/DotNetSdkRoslyn/csc.dll -nologo -optimize -langversion:9 -nostdlib -r:$lib/mscorlib.dll -r:$lib/System.dll -r:$lib/System.Core.dll \
  -out:Build/rounds.exe rounds/*.cs Assets/Strife/Practice/*.cs
blocks=Assets/Strife/Resources/practice.json
$mono/bin/mono Build/rounds.exe $blocks check
for way in same nothing houses walls mills "no walls" "no mortar" cuts "always on" twice; do $mono/bin/mono Build/rounds.exe $blocks ${1:-90} "$way" ${@:2} & done
wait
