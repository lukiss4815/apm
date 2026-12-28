# Stages: build → tests-build → base → tests | runtime.
# Compose builds `runtime` explicitly (target: runtime); `tests` runs Apm.AnsibleTooling.Tests inside the tooling image
# (docker.md §6). Only the stages a target needs are built, so a runtime build never publishes the tests.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY . .
# NuGet Audit runs in CI and local builds, not here (see api.Dockerfile).
RUN dotnet publish src/Apm.AnsibleTooling/Apm.AnsibleTooling.csproj -c Release -p:NuGetAudit=false \
    -r linux-x64 --self-contained true -p:InvariantGlobalization=true -o /app

FROM build AS tests-build
RUN dotnet publish tests/Apm.AnsibleTooling.Tests/Apm.AnsibleTooling.Tests.csproj -c Release -p:NuGetAudit=false \
    -r linux-x64 --self-contained true -p:InvariantGlobalization=true -o /tests

FROM python:3.13.18-slim AS base
ENV PIP_NO_CACHE_DIR=1 PIP_DISABLE_PIP_VERSION_CHECK=1 DOTNET_EnableDiagnostics=0
RUN apt-get update && apt-get install -y --no-install-recommends libstdc++6 && rm -rf /var/lib/apt/lists/*
COPY src/Apm.AnsibleTooling/requirements.txt /tmp/requirements.txt
# ansible-core==2.22.0, ansible-lint==26.11.0
RUN pip install -r /tmp/requirements.txt && rm /tmp/requirements.txt
# The tooling user must exist in /etc/passwd (Ansible looks the user up). It has no home directory: every request gets
# its own HOME in its work directory (ansible-integration.md §7.2).
RUN useradd --uid 10001 --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin apm
COPY docker/tooling/ansible.cfg /etc/apm/ansible.cfg
COPY docker/tooling/ansible-lint.yml /etc/apm/ansible-lint.yml

# Tooling tests against the real Ansible installation. APM_ANSIBLE_TESTS=1 enables the tests that need ansible;
# the content root variable lets WebApplicationFactory host the service from the published test directory.
FROM base AS tests
COPY --from=tests-build /tests /tests
ENV APM_ANSIBLE_TESTS=1 ASPNETCORE_TEST_CONTENTROOT_APM_ANSIBLETOOLING=/tests
USER 10001:10001
WORKDIR /tests
ENTRYPOINT ["/tests/Apm.AnsibleTooling.Tests"]

FROM base AS runtime
COPY --from=build /app /app
USER 10001:10001
WORKDIR /app
ENTRYPOINT ["/app/Apm.AnsibleTooling"]
