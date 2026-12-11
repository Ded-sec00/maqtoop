"""Check the live sign-in and connection dialog on an attached Android device."""

import re
import subprocess
import sys
import time
from xml.etree import ElementTree


def adb(*parts):
    return subprocess.run(
        ["adb", *parts], check=True, capture_output=True, text=True,
        encoding="utf-8", timeout=15,
    ).stdout


def find(label, *, visible_text=False):
    for _ in range(12):
        try:
            adb("shell", "uiautomator", "dump", "/sdcard/maqtoop-entry.xml")
            xml = adb("shell", "cat", "/sdcard/maqtoop-entry.xml")
            for node in ElementTree.fromstring(xml).iter("node"):
                if visible_text and node.get("clickable") == "true":
                    continue
                if any(node.get(key) == label for key in ("text", "content-desc")):
                    return node
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired, ElementTree.ParseError):
            pass
        time.sleep(1)
    raise AssertionError(f"Android did not expose {label!r}")


def main():
    find(sys.argv[1])
    menu = find("إعداد عنوان الخادم")
    x1, y1, x2, y2 = map(int, re.findall(r"\d+", menu.attrib["bounds"]))
    adb("shell", "input", "tap", str((x1 + x2) // 2), str((y1 + y2) // 2))
    find("إعداد عنوان الخادم", visible_text=True)
    find("حفظ")
    print("Android APK rendered sign-in and opened the connection dialog.")


if __name__ == "__main__":
    main()
