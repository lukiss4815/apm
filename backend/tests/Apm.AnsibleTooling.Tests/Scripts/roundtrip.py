"""DataLoader round trip of a generated playbook (ansible-integration.md §5.2, open item #27).

Usage: python3 -I roundtrip.py <playbook.yml> <expected.json> <marker-prefix>

Loads the playbook exactly as ansible-playbook does (DataLoader.load_from_file with trusted_as_template=True) and
compares it with expected.json, which was written from the generator's C# INPUT values (never from the YAML):

- strictly by type and value: str, bool, number, null, list and dict never match each other ("yes" != true,
  "1.0" != 1.0), and every dict key must load as a str; strings must be equal code point by code point (U+2028 is
  kept); numbers compare by value
  (an integral float is written as an integer on purpose, §5.2);
- only the values listed in expected.json "trustedPaths" (the untagged hosts and when, and the user strings D-17
  exempts) may be trusted as templates; every other string came from !unsafe and must not be; and no trusted string
  contains a template marker ({{, {% or {#);
- templating the whole play with Templar changes nothing and creates no file starting with <marker-prefix>
  (the fixtures contain lookup('pipe', 'touch <marker-prefix>...')).

Prints one JSON object {"ok": bool, "problems": [...]} and exits 0; any crash exits non-zero.
"""

import glob
import json
import sys

from ansible.parsing.dataloader import DataLoader
from ansible.template import Templar, is_trusted_as_template


def category(value):
    if value is None:
        return "null"
    if isinstance(value, bool):
        return "bool"
    if isinstance(value, (int, float)):
        return "number"
    if isinstance(value, str):
        return "str"
    if isinstance(value, list):
        return "list"
    if isinstance(value, dict):
        return "dict"
    return "other:" + type(value).__name__


def plain(value):
    """Untagged copy for messages and equality (tagged str subclasses print like str)."""
    if isinstance(value, dict):
        return {str(k): plain(v) for k, v in value.items()}
    if isinstance(value, list):
        return [plain(v) for v in value]
    if isinstance(value, bool) or value is None:
        return value
    if isinstance(value, str):
        return str(value)
    if isinstance(value, (int, float)):
        return value
    return repr(value)


def compare(path, actual, expected, problems):
    actual_category, expected_category = category(actual), category(expected)
    if actual_category != expected_category:
        problems.append(f"{path}: expected {expected_category} {expected!r}, got {actual_category} {plain(actual)!r}")
        return
    if expected_category == "dict":
        # JSON keys are strings, so every loaded key must be a str too: an unquoted 1 or 1.5 loads as int / float and
        # would otherwise pass once converted with str().
        for key in actual:
            if not isinstance(key, str):
                problems.append(f"{path}: key {key!r} loaded as {category(key)}, expected str")
        actual_keys = {str(k): k for k in actual}
        if set(actual_keys) != set(expected):
            problems.append(f"{path}: expected keys {sorted(expected)}, got {sorted(actual_keys)}")
            return
        for key, value in expected.items():
            compare(f"{path}/{key}", actual[actual_keys[key]], value, problems)
    elif expected_category == "list":
        if len(actual) != len(expected):
            problems.append(f"{path}: expected {len(expected)} items, got {len(actual)}")
            return
        for index, (a, e) in enumerate(zip(actual, expected)):
            compare(f"{path}/{index}", a, e, problems)
    elif expected_category == "str":
        if str(actual) != expected:
            problems.append(f"{path}: expected {expected!r}, got {str(actual)!r}")
    elif actual != expected:
        problems.append(f"{path}: expected {expected!r}, got {plain(actual)!r}")


def trusted_paths(path, value, found):
    if isinstance(value, dict):
        for key, item in value.items():
            trusted_paths(f"{path}/{key}", item, found)
    elif isinstance(value, list):
        for index, item in enumerate(value):
            trusted_paths(f"{path}/{index}", item, found)
    elif isinstance(value, str) and is_trusted_as_template(value):
        found[path] = str(value)


def main():
    playbook_path, expected_path, marker_prefix = sys.argv[1], sys.argv[2], sys.argv[3]
    with open(expected_path, encoding="utf-8") as handle:
        expected = json.load(handle)

    loader = DataLoader()
    loaded = loader.load_from_file(playbook_path, cache="none", trusted_as_template=True)

    problems = []
    compare("", loaded, expected["playbook"], problems)

    found = {}
    trusted_paths("", loaded, found)
    wanted = set(expected["trustedPaths"])
    for path in sorted(set(found) - wanted):
        problems.append(f"{path}: trusted as a template, but it is user data (must be !unsafe)")
    for path in sorted(wanted - set(found)):
        problems.append(f"{path}: expected to be trusted (untagged), but it is not")

    # Second line of defence (D-17): whatever the list says, a trusted string must never carry a template marker.
    for path, text in sorted(found.items()):
        for marker in ("{{", "{%", "{#"):
            if marker in text:
                problems.append(f"{path}: trusted as a template and contains {marker!r}")

    templated = Templar(loader=loader).template(loaded)
    if plain(templated) != plain(loaded):
        problems.append("templating the play changed it")

    markers = glob.glob(marker_prefix + "*")
    if markers:
        problems.append(f"a lookup was executed: {markers}")

    print(json.dumps({"ok": not problems, "problems": problems}, ensure_ascii=True))


if __name__ == "__main__":
    main()
