# Multi-arch base images (linux/arm64 host, amd64 CI — ADR-0009).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /source

COPY Directory.Build.props .
COPY src/DVault.Webhooks.Shared/DVault.Webhooks.Shared.csproj src/DVault.Webhooks.Shared/
COPY src/DVault.Webhooks.Seed/DVault.Webhooks.Seed.csproj src/DVault.Webhooks.Seed/
RUN dotnet restore src/DVault.Webhooks.Seed

COPY src/ src/
RUN dotnet publish src/DVault.Webhooks.Seed -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app .
# The per-service secret volumes inherit this ownership on first use, so the
# non-root user can write tokens and fixtures into them.
RUN mkdir -p /seed/receiver /seed/sender && chown -R app /seed
USER app
ENTRYPOINT ["dotnet", "DVault.Webhooks.Seed.dll"]
