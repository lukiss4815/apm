# Editor test fixtures

`modules.fixture.json` – the real responses of `GET /api/v1/modules/{fqcn}` for the 21 modules of the
catalog (ansible-core 2.22.0), as one object `{ "<fqcn>": <response> }`. Imported by specs only.

Record it again after an Ansible upgrade (agent-docs/ansible-integration.md §2): with the compose stack
running and the modules imported, request a token (`Get-ApmToken`, doc/WORKFLOW.md §7), call
`GET /api/v1/modules` and then `GET /api/v1/modules/{fqcn}` for each entry, write the object above and
format it with prettier. Do not edit the file by hand: the order of the keys of `choiceDescriptions`
(PostgreSQL `jsonb`) is part of what the tests check.
