# Test fixtures

## `ansible-doc-2.22.0.docs.json`

The real `ansible-doc` output of ansible-core **2.22.0** for the 21 modules of `backend/config/modules.json`: exactly the
`docs` object of a tooling `POST /v1/module-docs` response (only the `doc` object per module, no `examples`, `metadata`
or `return`). Used by:

- `Apm.Api.IntegrationTests` – `StubToolingHandler` serves it in place of the tooling service;
- `Apm.Application.Tests` – normalization tests (ansible-integration.md §3.4);
- `Apm.AnsibleTooling.Tests` – the in-image test fails when the live ansible-doc output no longer equals this file.

### Regenerate (when the Ansible pins change, ansible-integration.md §2)

With the compose stack running and the rebuilt tooling image (`docker compose up -d --build --force-recreate ansible-tooling`),
from the repository root, in **Git Bash** (PowerShell redirection would re-encode the file; `-T` avoids CRLF from a TTY):

```bash
mods=$(grep -o '"fqcn": "[^"]*"' backend/config/modules.json | sed 's/"fqcn": //' | paste -sd, -)
docker compose exec -T ansible-tooling python3 -I -c "
import json, sys, urllib.request
mods = json.loads('[' + sys.argv[1] + ']')
req = urllib.request.Request('http://127.0.0.1:8080/v1/module-docs', data=json.dumps({'modules': mods}).encode(), headers={'Content-Type': 'application/json'})
resp = json.load(urllib.request.urlopen(req, timeout=60))
assert resp['missing'] == [], resp['missing']
sys.stdout.write(json.dumps(resp['docs'], indent=2, ensure_ascii=False) + '\n')
" "$mods" > backend/tests/Fixtures/ansible-doc-<version>.docs.json
```

Then rename the file references in the three test projects (`<None Include=…>` and the path constants), and rerun
`Apm.AnsibleTooling.Tests` inside the tooling image (docker.md §6) and `dotnet test --solution Apm.slnx`.

## `install-nginx.yml`

Byte-identical copy of the golden playbook `agent-docs/reference/examples/install-nginx.yml` (ansible-integration.md
§5.7). The tooling image is built from `./backend`, so `Apm.AnsibleTooling.Tests` cannot read `agent-docs/`; its golden
test validates this copy with syntax-check and ansible-lint and the real configuration (both exit 0, zero SARIF
results). The CI `config` job fails when the copy differs from the reference – change both in the same PR.

## `generated/`

Generator output for the DataLoader round trip (ansible-integration.md §5.2, #27, delivered in B4): per hard case
`<case>.yml` (what `YamlPlaybookGenerator` writes) and `<case>.expected.json` (what Ansible must read, written from the
C# **input** values – never from the YAML – plus `trustedPaths`: `hosts`, `when` and the user strings D-17 exempts,
decided from the input values and `yaml11-unsafe-resolution.json`, never from the generator or its classifier).

- `Apm.Infrastructure.Tests` `GeneratedFixturesTests` defines the cases, generates them and compares both files byte
  by byte (CI `backend` job), so the fixtures always equal the current generator.
- `Apm.AnsibleTooling.Tests` `DataLoaderRoundTripTests` loads each `.yml` in the tooling image with Ansible's
  `DataLoader` (`Scripts/roundtrip.py`) and compares it with `expected.json` strictly by type and value.

Regenerate after a deliberate generator change (from `backend/`, Git Bash), review the diff, then rerun the tooling tests
in the image:

```bash
APM_REGENERATE_FIXTURES=1 dotnet test --project tests/Apm.Infrastructure.Tests --filter-class "Apm.Infrastructure.Tests.Yaml.GeneratedFixturesTests"
```

Never edit these files by hand, and never remove or weaken a case to make the round trip pass: a failing case is a
generator (or documentation) problem to fix.

## `yaml11-unsafe-resolution.json`

How Ansible's `DataLoader` reads each listed value when it is tagged `!unsafe`, per YAML style (double-quoted, and the
literal block style that can write it: `|-`, `|`, `|+`). Results: `str`, `bool`, `null`, `int`, `float`, `timestamp`, or
`error` (the document cannot be loaded). ansible-core re-resolves an `!unsafe` scalar as if it were plain, whatever its
style (D-17, ansible-integration.md §5.2). Used by:

- `Apm.Infrastructure.Tests` `Yaml11ResolutionTests` – the generator's classifier must say "non-string" exactly for
  the values Ansible does not read as `str`, and the generator must emit every value so that Ansible reads the string;
- `Apm.AnsibleTooling.Tests` `Yaml11ResolutionFixtureTests` – the in-image test fails when the file differs from what
  the installed Ansible produces now (e.g. after an Ansible upgrade).

The file is **produced**, never edited by hand – except the value list: to add a value, add `{"value": "…"}` to
`values` and regenerate. Regenerate with the tooling test image (docker.md §6), from the repository root in **Git Bash**:

```bash
docker build -f backend/docker/tooling.Dockerfile --target tests -t apm-tooling-tests backend
MSYS_NO_PATHCONV=1 docker run --rm --network none --user 10001:10001 --tmpfs /tmp --tmpfs /tmp/home:uid=10001,gid=10001 \
  -e HOME=/tmp/home -e ANSIBLE_CONFIG=/etc/apm/ansible.cfg --entrypoint python3 apm-tooling-tests \
  -I /tests/Scripts/capture_yaml11_resolution.py /tests/Fixtures/yaml11-unsafe-resolution.json \
  > backend/tests/Fixtures/yaml11-unsafe-resolution.json.new \
  && mv backend/tests/Fixtures/yaml11-unsafe-resolution.json.new backend/tests/Fixtures/yaml11-unsafe-resolution.json
```

(The image contains the file as it was when the image was built: rebuild the image after changing the value list.)
Review the diff, then run `dotnet test --solution Apm.slnx`: a changed resolution may need a classifier change.
