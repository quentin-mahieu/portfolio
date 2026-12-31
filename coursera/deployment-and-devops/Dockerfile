# syntax=docker/dockerfile:1
# Multi-stage build for the OrderFlow API.
# Stage 1 restores and publishes with the SDK image, stage 2 runs on the smaller ASP.NET runtime image as a non-root user.

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first with only the project file so dependency layers are cached between code changes.
COPY src/OrderFlow.Api/OrderFlow.Api.csproj src/OrderFlow.Api/
RUN dotnet restore src/OrderFlow.Api/OrderFlow.Api.csproj

COPY src/OrderFlow.Api/ src/OrderFlow.Api/
RUN dotnet publish src/OrderFlow.Api/OrderFlow.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    ASPNETCORE_ENVIRONMENT=Development

EXPOSE 8080

# The .NET 8 base image ships a non-root "app" user (UID 1654) exposed through APP_UID.
USER $APP_UID

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "OrderFlow.Api.dll"]
