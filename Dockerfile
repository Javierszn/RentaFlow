FROM mcr.microsoft.com/dotnet/sdk:8.0.428-bookworm-slim AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY backend/RentaFlow.Domain/RentaFlow.Domain.csproj backend/RentaFlow.Domain/
COPY backend/RentaFlow.Application/RentaFlow.Application.csproj backend/RentaFlow.Application/
COPY backend/RentaFlow.Infrastructure/RentaFlow.Infrastructure.csproj backend/RentaFlow.Infrastructure/
COPY backend/RentaFlow.Api/RentaFlow.Api.csproj backend/RentaFlow.Api/
RUN dotnet restore backend/RentaFlow.Api/RentaFlow.Api.csproj
COPY backend/ backend/
RUN dotnet publish backend/RentaFlow.Api/RentaFlow.Api.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl fontconfig tzdata \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/rentaflow && chown "$APP_UID:$APP_UID" /var/lib/rentaflow
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    FileStorage__Root=/var/lib/rentaflow
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "RentaFlow.Api.dll"]

