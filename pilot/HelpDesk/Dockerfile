# Built from pilot/ (the folder that holds HelpDesk/ and nuget.config), as docs/deployment.md describes:
#   docker build -f HelpDesk/Dockerfile -t helpdesk .
# The packages are not on nuget.org yet: build.ps1 puts them in .feed/ first.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
# nuget.config names ../artifacts/packages, which from /src is /artifacts/packages.
COPY .feed /artifacts/packages
RUN dotnet publish HelpDesk/HelpDesk.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "HelpDesk.dll"]
