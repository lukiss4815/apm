FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Apm.AnsibleTooling/Apm.AnsibleTooling.csproj -c Release \
    -r linux-x64 --self-contained true -p:InvariantGlobalization=true -o /app

FROM python:3.13-slim
ENV PIP_NO_CACHE_DIR=1 PIP_DISABLE_PIP_VERSION_CHECK=1 DOTNET_EnableDiagnostics=0
RUN apt-get update && apt-get install -y --no-install-recommends libstdc++6 && rm -rf /var/lib/apt/lists/*
COPY src/Apm.AnsibleTooling/requirements.txt /tmp/requirements.txt
# ansible-core==2.22.0, ansible-lint==26.11.0
RUN pip install -r /tmp/requirements.txt && rm /tmp/requirements.txt
# The tooling user must exist in /etc/passwd (Ansible looks the user up).
RUN useradd --uid 10001 --no-create-home --home-dir /tmp/home --shell /usr/sbin/nologin apm
COPY docker/tooling/ansible.cfg /etc/apm/ansible.cfg
COPY docker/tooling/ansible-lint.yml /etc/apm/ansible-lint.yml
COPY --from=build /app /app
USER 10001:10001
WORKDIR /app
ENTRYPOINT ["/app/Apm.AnsibleTooling"]
