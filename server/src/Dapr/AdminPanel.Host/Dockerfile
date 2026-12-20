FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS base
WORKDIR /app

# HNMO uses localized texts, which require the culture data of ICU.
# The alpine images don't contain it and run in the globalization-invariant mode by default.
# tzdata provides the IANA time zones (e.g. Europe/Berlin), which the alpine images don't contain either.
RUN apk add --no-cache icu-libs tzdata
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
EXPOSE 8080

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY ["Directory.Packages.props", "."]
COPY ["Directory.Build.props", "."]
COPY ["Dapr/AdminPanel.Host/HNMO.AdminPanel.Host.csproj", "Dapr/AdminPanel.Host/"]
RUN dotnet restore "Dapr/AdminPanel.Host/HNMO.AdminPanel.Host.csproj"
COPY . .
WORKDIR "/src/Dapr/AdminPanel.Host"
RUN dotnet build "HNMO.AdminPanel.Host.csproj" -c Release -o /app/build -p:SkipTypeScript=true -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false

FROM build AS publish
RUN dotnet publish "HNMO.AdminPanel.Host.csproj" -c Release -o /app/publish -p:SkipTypeScript=true -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
# The container runs as a non-root user, but /app belongs to root. The data protection
# key ring, which protects the admin panel sessions, needs a writable directory.
RUN mkdir -p /app/data-protection-keys && chmod 777 /app/data-protection-keys
# The key ring stays in this folder (mount a volume on it), not in the save folder the packaged HNMO uses.
ENV AdminPanel__Auth__DataProtectionKeyPath=/app/data-protection-keys
USER $APP_UID
ENTRYPOINT ["dotnet", "HNMO.AdminPanel.Host.dll"]
