# Multi-stage build: frontend static assets get baked into the backend's wwwroot,
# so the whole app ships as a single container/Deployment.
#
# Both build stages run on the build machine's native platform ($BUILDPLATFORM) and
# only cross-target the final image ($TARGETARCH), so multi-arch builds
# (linux/amd64 + linux/arm64) need no emulation.

FROM --platform=$BUILDPLATFORM node:26-alpine AS frontend-build
WORKDIR /src/frontend
COPY frontend/package*.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS backend-build
ARG TARGETARCH
WORKDIR /src
COPY global.json ./
WORKDIR /src/backend
COPY backend/*.csproj ./
RUN dotnet restore -a $TARGETARCH
COPY backend/ ./
COPY --from=frontend-build /src/frontend/dist ./wwwroot
RUN dotnet publish -c Release -a $TARGETARCH --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
COPY --from=backend-build /app ./
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
# The runtime image has no curl/wget, so the app probes itself (see Program.cs).
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD ["dotnet", "KubeVisualizer.Api.dll", "--healthcheck"]
# Run as the non-root `app` user that the .NET images ship with (UID 1654). Numeric,
# so Kubernetes can verify `runAsNonRoot` without resolving the user name.
USER $APP_UID
ENTRYPOINT ["dotnet", "KubeVisualizer.Api.dll"]
