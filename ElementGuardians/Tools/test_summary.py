"""Prints a one-line NUnit summary plus every failing test with its message."""
import sys
import xml.etree.ElementTree as ET

root = ET.parse(sys.argv[1]).getroot()
print(root.get("result"), "total", root.get("total"), "passed", root.get("passed"), "failed", root.get("failed"))
for case in root.iter("test-case"):
    if case.get("result") != "Passed":
        msg = case.find(".//message")
        print("FAIL", case.get("fullname"), (msg.text or "").strip()[:400] if msg is not None else "")
