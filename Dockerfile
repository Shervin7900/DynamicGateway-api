FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/AiGateway/AiGateway.csproj src/AiGateway/
RUN dotnet restore src/AiGateway/AiGateway.csproj
COPY src/AiGateway/ src/AiGateway/
RUN dotnet publish src/AiGateway/AiGateway.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
# EthioDeploy routes web traffic to port 3000.
ENV ASPNETCORE_HTTP_PORTS=3000
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
RUN mkdir -p /app/data /app/keys && chown -R $APP_UID:$APP_UID /app
USER $APP_UID
EXPOSE 3000
ENTRYPOINT ["dotnet", "AiGateway.dll"]
