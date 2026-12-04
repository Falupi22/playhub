# syntax=docker/dockerfile:1
# One image: the React app is built and served as static files by the ASP.NET Core server.

FROM node:20-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api
WORKDIR /src
COPY server/PlayHub.sln ./
COPY server/src/PlayHub.Api/PlayHub.Api.csproj src/PlayHub.Api/
RUN dotnet restore src/PlayHub.Api/PlayHub.Api.csproj
COPY server/src/ src/
RUN dotnet publish src/PlayHub.Api/PlayHub.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
COPY --from=api /out ./
COPY --from=web /web/dist ./wwwroot
# Sign-in keys go to /data/keys when DataProtection__KeysPath points there (docker compose mounts a volume);
# without it (e.g. on Railway) they are stored in the database.
RUN mkdir -p /data/keys && chown -R app:app /data
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "PlayHub.Api.dll"]
