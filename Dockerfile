# One image serves both the API and the built web app (single-site deployment).

# ── 1. Build the web app. Vite writes into the API's wwwroot (see frontend/vite.config.ts). ──────────────────────
FROM node:22-alpine AS web
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# ── 2. Publish the API with the built web app inside. ──────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY backend/src/ backend/src/
COPY --from=web /src/backend/src/CourseScheduling.Api/wwwroot backend/src/CourseScheduling.Api/wwwroot
RUN dotnet publish backend/src/CourseScheduling.Api/CourseScheduling.Api.csproj -c Release -o /app/publish

# ── 3. Run. ────────────────────────────────────────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=api /app/publish ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    DOTNET_gcServer=0
# The platform sets PORT; the app listens on it (see Program.cs). Secrets (DATABASE_URL, the first admin) come from environment variables.
USER $APP_UID
ENTRYPOINT ["dotnet", "CourseScheduling.Api.dll"]
