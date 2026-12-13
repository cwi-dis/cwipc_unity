#!/usr/bin/env python3
"""Check that stats records format their numbers independent of the locale (#98).

A stats record written as Statistics.Output(name, $"field={value:F2}") is formatted with the
current culture before Output() sees it: on a machine with a decimal comma (nl-NL) that gives
"12,34", which breaks the "name=value, name=value" format that VRTstatistics parses.
Numbers with decimals go through Statistics.Num(value, decimals) instead.

This flags every interpolation hole with a numeric format specifier ({x:F2}, {x:G}, {x:N1},
{x:0.00}, ...) inside a Statistics.Output(...) call. It can't see the type of a plain {x}, and
it doesn't follow a message built in a variable first: those are left to review.

Usage: check_stats_locale.py DIR...
"""
import pathlib
import re
import sys

CALL = re.compile(r"Statistics\.Output\(")
HOLE = re.compile(r"\{([^{}:]+):([^{}]+)\}")


def call_text(source, start):
    """The text of the call starting at start, up to its matching closing parenthesis."""
    depth = 0
    for i in range(source.index("(", start), len(source)):
        if source[i] == "(":
            depth += 1
        elif source[i] == ")":
            depth -= 1
            if depth == 0:
                return source[start:i + 1]
    return source[start:]


def main(dirs):
    problems = []
    for d in dirs:
        for path in sorted(pathlib.Path(d).rglob("*.cs")):
            source = path.read_text(encoding="utf-8-sig")
            for m in CALL.finditer(source):
                text = call_text(source, m.start())
                for hole in HOLE.finditer(text):
                    line = source.count("\n", 0, m.start() + hole.start()) + 1
                    problems.append(f"{path}:{line}: {{{hole.group(1)}:{hole.group(2)}}} in a stats record "
                                    f"depends on the locale; use Statistics.Num({hole.group(1).strip()}, decimals)")
    for p in problems:
        print(p)
    if problems:
        print(f"{len(problems)} locale-dependent number(s) in stats records (#98)")
        return 1
    print("Stats records: no locale-dependent number formats")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:] or ["."]))
