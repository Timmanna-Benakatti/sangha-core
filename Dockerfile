# One image: the React app is built into the API's wwwroot and served by it.

FROM node:22-alpine AS web
WORKDIR /src/web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build -- --outDir /out/wwwroot

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY db/ db/
COPY api/ api/
RUN dotnet publish api/src/Sangha.Api/Sangha.Api.csproj -c Release -o /out/app
COPY --from=web /out/wwwroot /out/app/wwwroot

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# Npgsql probes for Kerberos (GSSAPI) at start-up; without this library it logs
# "Cannot load library libgssapi_krb5.so.2". We don't use Kerberos, but having
# the library keeps the log clean.
# Backups use pg_dump and pg_restore; they come from PostgreSQL's own packages so the version
# matches the database server (16), whatever version the base image's distribution ships.
RUN apt-get update \
 && apt-get install -y --no-install-recommends libgssapi-krb5-2 ca-certificates curl \
 && install -d /usr/share/postgresql-common/pgdg \
 && curl -fsSL -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc https://www.postgresql.org/media/keys/ACCC4CF8.asc \
 && . /etc/os-release \
 && echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt $VERSION_CODENAME-pgdg main" > /etc/apt/sources.list.d/pgdg.list \
 && apt-get update \
 && apt-get install -y --no-install-recommends postgresql-client-16 \
 && apt-get purge -y curl && apt-get autoremove -y \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=api /out/app ./
ENV ASPNETCORE_URLS=http://+:8080 \
    TZ=Asia/Kolkata \
    Backup__Folder=/app/backups \
    Backup__ToolsFolder=/usr/lib/postgresql/16/bin
# Backups are written here; mount a folder or volume on it so they live outside the container
RUN mkdir -p /app/backups && chown $APP_UID /app/backups
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Sangha.Api.dll"]
