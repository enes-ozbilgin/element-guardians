#!/usr/bin/env bash
# Usage: Tools/build.sh [BuildDev|BuildAll|Release|BuildServer|BuildClientDev]   (run from ElementGuardians/)
#   Release: the one exe that ships -> ../Build/Release/ElementGuardians/
U="${UNITY:-/c/Program Files/Unity/Hub/Editor/6000.3.25f1/Editor/Unity.exe}"
method="${1:-BuildDev}"
[ "$method" = Release ] && method=BuildRelease
mkdir -p ../Build/Logs
"$U" -batchmode -nographics -quit -projectPath . -executeMethod "EG.EditorTools.BuildScript.$method" -logFile ../Build/Logs/build.log
code=$?
grep -E "EG_BUILD|error CS" ../Build/Logs/build.log
exit $code
