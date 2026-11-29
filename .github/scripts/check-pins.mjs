// Version pins that live in more than one file must agree (docker.md §1). Run by the CI `config` job:
//   node .github/scripts/check-pins.mjs [repository root]
// Dependabot updates one file per PR; this check fails such a PR until the paired files are updated in the same PR.
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const root = process.argv[2] ?? '.';
const read = (path) => readFileSync(join(root, path), 'utf8');
const failures = [];
const all = (text, pattern) => [...text.matchAll(pattern)].map((m) => m[1]);

function agree(name, entries) {
  const values = new Set(entries.flatMap(([, list]) => list));
  const missing = entries.filter(([, list]) => list.length === 0).map(([file]) => file);
  if (missing.length > 0) failures.push(`${name}: no pin found in ${missing.join(', ')}`);
  if (values.size > 1) {
    failures.push(`${name} differs: ${entries.map(([file, list]) => `${file}=${[...new Set(list)].join('/')}`).join(', ')}`);
  }
  if (missing.length === 0 && values.size === 1) console.log(`OK ${name} = ${[...values][0]}`);
}

// 1. PostgreSQL: compose and both Testcontainers fixtures.
agree('postgres image', [
  ['docker-compose.yml', all(read('docker-compose.yml'), /^\s*image:\s*postgres:([\w.-]+)\s*$/gm)],
  ['PostgresContainerFixture.cs', all(read('backend/tests/Apm.Api.IntegrationTests/Infrastructure/PostgresContainerFixture.cs'), /PostgreSqlBuilder\("postgres:([\w.-]+)"\)/g)],
  ['PostgresFixture.cs', all(read('backend/tests/Apm.Infrastructure.Tests/Database/PostgresFixture.cs'), /PostgreSqlBuilder\("postgres:([\w.-]+)"\)/g)],
]);

// 2. .NET SDK: global.json (local builds and CI) and both Dockerfiles.
agree('.NET SDK', [
  ['backend/global.json', [JSON.parse(read('backend/global.json')).sdk?.version].filter(Boolean)],
  ['api.Dockerfile', all(read('backend/docker/api.Dockerfile'), /dotnet\/sdk:([\w.-]+)/g)],
  ['tooling.Dockerfile', all(read('backend/docker/tooling.Dockerfile'), /dotnet\/sdk:([\w.-]+)/g)],
]);

// 3. ASP.NET Core runtime: the aspnet base image and the packages that must match the shared framework
//    (Microsoft.AspNetCore.* and Microsoft.Extensions.*, architecture.md §2.1).
const packages = read('backend/Directory.Packages.props');
agree('ASP.NET Core runtime', [
  ['api.Dockerfile (aspnet)', all(read('backend/docker/api.Dockerfile'), /dotnet\/aspnet:([\w.-]+)/g)],
  ['Directory.Packages.props', all(packages, /<PackageVersion Include="Microsoft\.(?:AspNetCore|Extensions)\.[^"]+" Version="([^"]+)"/g)],
]);

if (failures.length > 0) {
  for (const f of failures) console.error(`::error::${f}`);
  process.exit(1);
}
console.log('pin check: OK');
