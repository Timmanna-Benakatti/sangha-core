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
RUN apt-get update \
 && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=api /out/app ./
ENV ASPNETCORE_URLS=http://+:8080 \
    TZ=Asia/Kolkata
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Sangha.Api.dll"]
