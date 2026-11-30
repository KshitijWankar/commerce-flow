# syntax=docker/dockerfile:1.7@sha256:a57df69d0ea827fb7266491f2813635de6f17269be881f696fbfdf2d83dda33e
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
COPY tools/CommerceFlow.Deployment/ tools/CommerceFlow.Deployment/
COPY tests/CommerceFlow.IntegrationTests/TestSqlEndpoint.cs tests/CommerceFlow.IntegrationTests/TestSqlEndpoint.cs
RUN --mount=type=cache,target=/root/.nuget/packages dotnet restore tools/CommerceFlow.Deployment/CommerceFlow.Deployment.csproj
COPY src/ src/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish tools/CommerceFlow.Deployment/CommerceFlow.Deployment.csproj --no-restore -c Release -o /publish /p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-azurelinux3.0-distroless-extra@sha256:da893b71661abc2dad782fac22d084db80a86dd7916e60d3e8fea3ffbdbbcee4
WORKDIR /app
COPY --from=build /publish/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "CommerceFlow.Deployment.dll"]
