# APM web

Angular client of APM. Conventions, environments and screens: [agent-docs/frontend.md](../agent-docs/frontend.md).

| Command | Purpose |
|---|---|
| `npm start` | Dev server against the local backend (`http://localhost:5080`) |
| `npm start -- -c mock` | Dev server against the Prism mock (`docker compose --profile mock up -d api-mock`) |
| `npm run api:generate` | Regenerate `src/app/api/generated/` from the contract and commit the result |
| `npm run lint` / `npm test` / `npm run build` | Lint, unit tests (single run), production build |
