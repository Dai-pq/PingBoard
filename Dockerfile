# Stage 1: Build & Publish
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

# Copy build props & project files first for optimal layer caching
COPY Directory.Build.props .editorconfig ./
COPY src/PingBoard.Domain/PingBoard.Domain.csproj src/PingBoard.Domain/
COPY src/PingBoard.Application/PingBoard.Application.csproj src/PingBoard.Application/
COPY src/PingBoard.Infrastructure/PingBoard.Infrastructure.csproj src/PingBoard.Infrastructure/
COPY src/PingBoard.Web/PingBoard.Web.csproj src/PingBoard.Web/

RUN dotnet restore src/PingBoard.Web/PingBoard.Web.csproj

# Copy source code and publish
COPY src/ src/
RUN dotnet publish src/PingBoard.Web/PingBoard.Web.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# Stage 2: Minimal Alpine Runtime with ICU + TZData + non-root /app/keys
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
RUN apk add --no-cache icu-libs tzdata \
    && mkdir -p /app/keys \
    && chown -R $APP_UID:$APP_UID /app/keys

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_URLS=http://+:8080

WORKDIR /app
COPY --from=build /app/publish .

USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["dotnet", "PingBoard.Web.dll"]
