# Multi-arch base images (linux/arm64 host, amd64 CI — ADR-0009).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /source

COPY Directory.Build.props .
COPY src/DVault.Webhooks.Shared/DVault.Webhooks.Shared.csproj src/DVault.Webhooks.Shared/
COPY src/DVault.Webhooks.Receiver/DVault.Webhooks.Receiver.csproj src/DVault.Webhooks.Receiver/
RUN dotnet restore src/DVault.Webhooks.Receiver

COPY src/ src/
RUN dotnet publish src/DVault.Webhooks.Receiver -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
# curl is needed by the compose healthcheck against /healthz.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "DVault.Webhooks.Receiver.dll"]
