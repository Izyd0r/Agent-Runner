# ==============================================================================
# Build & Dev stage (.NET 10 SDK + Git)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

RUN apt-get update \
    && apt-get install -y --no-install-recommends git curl \
    && rm -rf /var/lib/apt/lists/*

# Copy project file first so NuGet restore layer is cached
COPY AgentHub.Api/AgentHub.Api.csproj AgentHub.Api/
RUN dotnet restore AgentHub.Api/AgentHub.Api.csproj

COPY AgentHub.Api/ AgentHub.Api/
RUN dotnet publish AgentHub.Api/AgentHub.Api.csproj -c Release -o /app --no-restore

# ==============================================================================
# Test stage (runs Unit + Integration tests inside Docker)
# ==============================================================================
FROM build AS test
COPY Agent-Runner.slnx ./
COPY AgentHub.Api.UnitTests/ AgentHub.Api.UnitTests/
COPY AgentHub.Api.IntegrationTests/ AgentHub.Api.IntegrationTests/
RUN dotnet restore Agent-Runner.slnx

ENTRYPOINT ["dotnet", "test", "Agent-Runner.slnx", "--no-restore", "--verbosity", "normal"]

# ==============================================================================
# Runtime stage (ASP.NET Core 10 + Git for repository cloning/worktrees)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends git curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .

# Ensure SQLite App_Data and Git workspace directories exist and are writable by non-root $APP_UID
RUN mkdir -p /app/App_Data /workspaces \
    && chown -R $APP_UID:$APP_UID /app /workspaces

ENV ASPNETCORE_URLS=http://+:8080 \
    ConnectionStrings__Default="Data Source=/app/App_Data/app.db" \
    Workspaces__Root=/workspaces

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AgentHub.Api.dll"]