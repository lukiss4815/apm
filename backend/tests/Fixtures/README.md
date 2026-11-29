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
