FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# copy csproj first so the restore layer is cached
COPY AgentHub.Api/AgentHub.Api.csproj AgentHub.Api/
RUN dotnet restore AgentHub.Api/AgentHub.Api.csproj
COPY AgentHub.Api/ AgentHub.Api/
RUN dotnet publish AgentHub.Api/AgentHub.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AgentHub.Api.dll"]