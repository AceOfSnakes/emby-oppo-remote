#!/usr/bin/env python3
# Package Center changelog (index.json) from a CHANGELOG section: plain text, <br> between lines, "• " bullets,
# no Markdown marks, no manual install line; ends with the link to the full release notes. Suggested by AceOfSnakes (issue #5).
import re, sys
text = open(sys.argv[1], encoding="utf-8").read()
blocks, cur = [], None
for line in text.splitlines():
    s = line.strip()
    if not s or s.startswith("<img ") or s.startswith("**Install:**"):
        cur = None
        continue
    if s.startswith(("- ", "* ")):
        cur = ["• " + s[2:]]
        blocks.append(cur)
    elif cur is None:
        cur = [s]
        blocks.append(cur)
    else:
        cur.append(s)
def plain(s):
    s = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", s)
    s = re.sub(r"(\*\*|__|`)", "", s)
    s = re.sub(r"(?<![\w*])\*([^*]+)\*(?!\w)", r"\1", s)
    return s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
out = "<br>".join(plain(" ".join(b)) for b in blocks)
if len(sys.argv) > 2:
    out += "<br><br>Full release notes: " + sys.argv[2]
print(out)
