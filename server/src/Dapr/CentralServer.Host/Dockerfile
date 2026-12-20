FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS base
WORKDIR /app

# HNMO uses localized texts, which require the culture data of ICU.
# The alpine images don't contain it and run in the globalization-invariant mode by default.
# tzdata provides the IANA time zones (e.g. Europe/Berlin), which the alpine images don't contain either.
RUN apk add --no-cache icu-libs tzdata
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
EXPOSE 8080
EXPOSE 44405
EXPOSE 45980

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY ["Directory.Packages.props", "."]
COPY ["Directory.Build.props", "."]
COPY ["Dapr/CentralServer.Host/HNMO.CentralServer.Host.csproj", "Dapr/CentralServer.Host/"]
RUN dotnet restore "Dapr/CentralServer.Host/HNMO.CentralServer.Host.csproj"
COPY . .
WORKDIR "/src/Dapr/CentralServer.Host"
RUN dotnet build "HNMO.CentralServer.Host.csproj" -c Release -o /app/build -p:SkipTypeScript=true -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false

FROM build AS publish
RUN dotnet publish "HNMO.CentralServer.Host.csproj" -c Release -o /app/publish -p:SkipTypeScript=true -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "HNMO.CentralServer.Host.dll"]
