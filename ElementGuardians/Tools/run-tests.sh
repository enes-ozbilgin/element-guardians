#!/usr/bin/env bash
# Usage: Tools/run-tests.sh [EditMode|PlayMode] [Category]  (run from ElementGuardians/)
# Without a category every test but the Slow set runs; `Tools/run-tests.sh EditMode Slow` runs only that set (minutes).
PLATFORM=${1:-EditMode}
CATEGORY=${2:-}
NAME="${PLATFORM,,}${CATEGORY:+-${CATEGORY,,}}"
U="${UNITY:-/c/Program Files/Unity/Hub/Editor/6000.3.25f1/Editor/Unity.exe}"
mkdir -p ../Build/Tests ../Build/Logs
"$U" -batchmode -nographics -projectPath . -runTests -testPlatform "$PLATFORM" -testCategory "${CATEGORY:-!Slow}" \
  -testResults "../Build/Tests/$NAME.xml" -logFile "../Build/Logs/$NAME.log"
code=$?
grep -E "error CS" "../Build/Logs/$NAME.log" | sort -u | head -20
python Tools/test_summary.py "../Build/Tests/$NAME.xml"
exit $code
