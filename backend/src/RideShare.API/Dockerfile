# Build context: ./backend
# Example: docker build -f backend/src/RideShare.API/Dockerfile -t rideshare-api backend

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy build props and project files first for optimal Docker layer caching
COPY Directory.Build.props .editorconfig RideShare.sln ./
COPY src/RideShare.Domain/RideShare.Domain.csproj src/RideShare.Domain/
COPY src/RideShare.Application/RideShare.Application.csproj src/RideShare.Application/
COPY src/RideShare.Infrastructure/RideShare.Infrastructure.csproj src/RideShare.Infrastructure/
COPY src/RideShare.API/RideShare.API.csproj src/RideShare.API/

RUN dotnet restore src/RideShare.API/RideShare.API.csproj

COPY src/ src/
RUN dotnet publish src/RideShare.API/RideShare.API.csproj -c Release -o /app/publish --no-restore

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health HTTP/1.0\r\nHost: localhost\r\n\r\n" >&3 && grep -q "200 OK" <&3' || exit 1

ENTRYPOINT ["dotnet", "RideShare.API.dll"]
