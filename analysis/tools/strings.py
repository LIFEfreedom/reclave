"""Extract string literals from the IDA listing: label, line, text.

Usage: python strings.py ida/Enclave.exe.asm > work/strings.tsv
IDA splits long literals over several `db` lines; they are joined here.
"""
import re
import sys

LABEL_DB = re.compile(r"^([A-Za-z_?@$][\w?@$]*)\s+db\s+(.*)$")
CONT_DB = re.compile(r"^\s*db\s+(.*)$")
TOKEN = re.compile(r"'((?:[^']|'')*)'|\b([0-9A-F]+h|\d+)\b")


def decode(body):
    out = []
    for text, num in TOKEN.findall(body):
        if num:
            n = int(num[:-1], 16) if num.endswith("h") else int(num)
            if n == 0:
                return "".join(out), True
            out.append(chr(n))
        else:
            out.append(text.replace("''", "'"))
    return "".join(out), False


def main(path):
    cur = None
    with open(path, encoding="latin-1") as f:
        for lineno, raw in enumerate(f, 1):
            line = raw.rstrip("\r\n")
            m = LABEL_DB.match(line)
            if m and "'" in m.group(2):
                if cur:
                    yield cur
                text, done = decode(m.group(2))
                cur = [m.group(1), lineno, text]
                if done:
                    yield cur
                    cur = None
                continue
            m = CONT_DB.match(line)
            if m and cur and "'" in m.group(1):
                text, done = decode(m.group(1))
                cur[2] += text
                if done:
                    yield cur
                    cur = None
                continue
            if cur:
                yield cur
                cur = None
    if cur:
        yield cur


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    for label, lineno, text in main(sys.argv[1]):
        esc = text.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n").replace("\r", "\\r")
        print(f"{label}\t{lineno}\t{esc}")
