FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src

# Project and lock files first, so the restore is cached until they change.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/EventBooking.Core/EventBooking.Core.csproj src/EventBooking.Core/packages.lock.json src/EventBooking.Core/
COPY src/EventBooking.Data/EventBooking.Data.csproj src/EventBooking.Data/packages.lock.json src/EventBooking.Data/
COPY src/EventBooking.Web/EventBooking.Web.csproj src/EventBooking.Web/packages.lock.json src/EventBooking.Web/
RUN dotnet restore src/EventBooking.Web/EventBooking.Web.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/EventBooking.Web/EventBooking.Web.csproj -c Release --no-restore -o /app -p:UseAppHost=false

# Chiseled: no shell or package manager. "extra" adds ICU and time zones for Europe/London.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "EventBooking.Web.dll"]
