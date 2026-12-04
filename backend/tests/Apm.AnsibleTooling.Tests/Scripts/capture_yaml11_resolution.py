"""Captures how Ansible's loader reads !unsafe scalars (D-17, ansible-integration.md §5.2).

Usage: python3 -I capture_yaml11_resolution.py <fixture.json>

Reads the value list from the fixture (backend/tests/Fixtures/yaml11-unsafe-resolution.json), writes every value as
`x: !unsafe ...` in every style that can represent it, loads each document with Ansible's DataLoader and prints the
complete fixture (values in their order, ASCII-only JSON, LF) on stdout. The in-image test compares this output with
the committed file byte by byte; to regenerate, write the output over the file (backend/tests/Fixtures/README.md).

Styles: "double-quoted" (always); "literal-strip" (|-, a value without line breaks); "literal-clip" (|, exactly one
trailing line break); "literal-keep" (|+, two or more trailing line breaks). A block style is skipped when the text
would need an indentation indicator (it starts with a space or a tab) or has a line break before its end.
Results: str, bool, null, int, float, timestamp, or error (the document cannot be loaded).
"""

import datetime
import importlib.metadata
import json
import sys

from ansible.parsing.dataloader import DataLoader

COMMENT = (
    "How Ansible's DataLoader reads each value tagged !unsafe, per YAML style. Produced in the tooling image by "
    "backend/tests/Apm.AnsibleTooling.Tests/Scripts/capture_yaml11_resolution.py from the value list of this file; "
    "the in-image test Yaml11ResolutionFixtureTests fails when it is out of date (regenerate: "
    "backend/tests/Fixtures/README.md). Apm.Infrastructure.Tests checks the generator's classifier against it (D-17)."
)


def category(value):
    if value is None:
        return "null"
    if isinstance(value, bool):
        return "bool"
    if isinstance(value, int):
        return "int"
    if isinstance(value, float):
        return "float"
    if isinstance(value, (datetime.date, datetime.datetime)):
        return "timestamp"
    if isinstance(value, str):
        return "str"
    return "other:" + type(value).__name__


def documents(value):
    """(style, YAML text) for every style that can represent the value exactly."""
    # JSON string escapes are valid YAML double-quoted escapes; ensure_ascii keeps the document ASCII.
    yield "double-quoted", "x: !unsafe " + json.dumps(value, ensure_ascii=True) + "\n"

    body = value.rstrip("\n")
    trailing = len(value) - len(body)
    if "\n" in body or body[:1] in (" ", "\t"):
        return
    content = "  " + body + "\n" if body else ""
    if trailing == 0:
        yield "literal-strip", "x: !unsafe |-\n" + content
    elif trailing == 1 and body:
        yield "literal-clip", "x: !unsafe |\n" + content
    elif trailing >= 2 and body:
        yield "literal-keep", "x: !unsafe |+\n" + content + "\n" * (trailing - 1)


def resolve(text):
    try:
        return category(DataLoader().load(text)["x"])
    except Exception:  # any load failure (constructor error, KeyError, ...) rejects the whole document
        return "error"


def main():
    with open(sys.argv[1], encoding="utf-8") as handle:
        values = [entry["value"] for entry in json.load(handle)["values"]]

    fixture = {
        "$comment": COMMENT,
        "ansibleCore": importlib.metadata.version("ansible-core"),
        "values": [{"value": value, "results": {style: resolve(text) for style, text in documents(value)}} for value in values],
    }
    sys.stdout.write(json.dumps(fixture, indent=2, ensure_ascii=True) + "\n")


if __name__ == "__main__":
    main()
