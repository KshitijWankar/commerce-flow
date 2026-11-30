# syntax=docker/dockerfile:1.7@sha256:a57df69d0ea827fb7266491f2813635de6f17269be881f696fbfdf2d83dda33e
FROM node:24.11.1-bookworm-slim@sha256:48abc13a19400ca3985071e287bd405a1d99306770eb81d61202fb6b65cf0b57 AS assets
WORKDIR /source/src/CommerceFlow.Web
COPY src/CommerceFlow.Web/package*.json ./
RUN npm ci --ignore-scripts --no-fund
COPY third-party/ /source/third-party/
COPY scripts/verify-web-assets.mjs /source/scripts/verify-web-assets.mjs
RUN node /source/scripts/verify-web-assets.mjs
FROM mcr.microsoft.com/dotnet/sdk:10.0.403-noble@sha256:212fe4cb74627d5adf9817a4088906ae3edff1bd853bb27565d4b46731efe61e AS build
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY ["src/CommerceFlow.API/CommerceFlow.API.csproj", "src/CommerceFlow.API/"]
COPY ["src/CommerceFlow.Application/CommerceFlow.Application.csproj", "src/CommerceFlow.Application/"]
COPY ["src/CommerceFlow.Contracts/CommerceFlow.Contracts.csproj", "src/CommerceFlow.Contracts/"]
COPY ["src/CommerceFlow.Domain/CommerceFlow.Domain.csproj", "src/CommerceFlow.Domain/"]
COPY ["src/CommerceFlow.Gateway/CommerceFlow.Gateway.csproj", "src/CommerceFlow.Gateway/"]
COPY ["src/CommerceFlow.Infrastructure/CommerceFlow.Infrastructure.csproj", "src/CommerceFlow.Infrastructure/"]
COPY ["src/CommerceFlow.Inventory.API/CommerceFlow.Inventory.API.csproj", "src/CommerceFlow.Inventory.API/"]
COPY ["src/CommerceFlow.Inventory.Application/CommerceFlow.Inventory.Application.csproj", "src/CommerceFlow.Inventory.Application/"]
COPY ["src/CommerceFlow.Inventory.Infrastructure/CommerceFlow.Inventory.Infrastructure.csproj", "src/CommerceFlow.Inventory.Infrastructure/"]
COPY ["src/CommerceFlow.Messaging/CommerceFlow.Messaging.csproj", "src/CommerceFlow.Messaging/"]
COPY ["src/CommerceFlow.Notifications.Application/CommerceFlow.Notifications.Application.csproj", "src/CommerceFlow.Notifications.Application/"]
COPY ["src/CommerceFlow.Notifications.Domain/CommerceFlow.Notifications.Domain.csproj", "src/CommerceFlow.Notifications.Domain/"]
COPY ["src/CommerceFlow.Notifications.Infrastructure/CommerceFlow.Notifications.Infrastructure.csproj", "src/CommerceFlow.Notifications.Infrastructure/"]
COPY ["src/CommerceFlow.Notifications.Worker/CommerceFlow.Notifications.Worker.csproj", "src/CommerceFlow.Notifications.Worker/"]
COPY ["src/CommerceFlow.Payments.API/CommerceFlow.Payments.API.csproj", "src/CommerceFlow.Payments.API/"]
COPY ["src/CommerceFlow.Payments.Application/CommerceFlow.Payments.Application.csproj", "src/CommerceFlow.Payments.Application/"]
COPY ["src/CommerceFlow.Payments.Infrastructure/CommerceFlow.Payments.Infrastructure.csproj", "src/CommerceFlow.Payments.Infrastructure/"]
COPY ["src/CommerceFlow.ServiceDefaults/CommerceFlow.ServiceDefaults.csproj", "src/CommerceFlow.ServiceDefaults/"]
COPY ["src/CommerceFlow.Transport.RabbitMQ/CommerceFlow.Transport.RabbitMQ.csproj", "src/CommerceFlow.Transport.RabbitMQ/"]
COPY ["src/CommerceFlow.Web/CommerceFlow.Web.csproj", "src/CommerceFlow.Web/"]
RUN --mount=type=cache,target=/root/.nuget/packages dotnet restore src/CommerceFlow.Web/CommerceFlow.Web.csproj
COPY src/ src/
COPY tools/CommerceFlow.HealthProbe/ tools/CommerceFlow.HealthProbe/
RUN dotnet publish tools/CommerceFlow.HealthProbe/CommerceFlow.HealthProbe.csproj -c Release -o /probe /p:UseAppHost=false
COPY --from=assets /source/src/CommerceFlow.Web/wwwroot/vendor/signalr/ src/CommerceFlow.Web/wwwroot/vendor/signalr/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish src/CommerceFlow.Web/CommerceFlow.Web.csproj --no-restore -c Release -o /publish /p:UseAppHost=false
# Writable directories are prepared in the SDK stage: the runtime has no shell.
RUN mkdir -p /runtime-writable/keys /runtime-writable/mail
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-azurelinux3.0-distroless-extra@sha256:da893b71661abc2dad782fac22d084db80a86dd7916e60d3e8fea3ffbdbbcee4 AS runtime
WORKDIR /app
COPY --from=build /publish/ ./
COPY --from=build /probe/ /app/
COPY --from=build --chown=1654:1654 /runtime-writable/ /var/
ENV ASPNETCORE_URLS=https://+:8443 DOTNET_EnableDiagnostics=0 CF_HEALTH_HOST=web
EXPOSE 8443
HEALTHCHECK --interval=10s --timeout=5s --start-period=20s --retries=18 CMD ["dotnet", "/app/CommerceFlow.HealthProbe.dll"]
USER $APP_UID
ENTRYPOINT ["dotnet", "CommerceFlow.Web.dll"]
