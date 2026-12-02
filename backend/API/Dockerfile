# Build context: ./backend
# Example: docker build -f backend/API/Dockerfile -t rideshare-api backend

# TODO(#19): Upgrade base images to mcr.microsoft.com/dotnet/aspnet:10.0 and sdk:10.0
FROM mcr.microsoft.com/dotnet/aspnet:6.0 AS base
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && adduser --disabled-password --gecos "" --home /app --no-create-home appuser

FROM mcr.microsoft.com/dotnet/sdk:6.0 AS build
WORKDIR /src

# Copy build props and project files first for optimal Docker layer caching
COPY Directory.Build.props .editorconfig RideShare.sln ./
COPY API/API.csproj API/
COPY API.DTO.v1/API.DTO.v1.csproj API.DTO.v1/
COPY BLL.App/BLL.App.csproj BLL.App/
COPY BLL.App.DTO/BLL.App.DTO.csproj BLL.App.DTO/
COPY BLL.Base/BLL.Base.csproj BLL.Base/
COPY Contracts.BLL.App/Contracts.BLL.App.csproj Contracts.BLL.App/
COPY Contracts.BLL.Base/Contracts.BLL.Base.csproj Contracts.BLL.Base/
COPY Contracts.DAL.App/Contracts.DAL.App.csproj Contracts.DAL.App/
COPY Contracts.DAL.Base/Contracts.DAL.Base.csproj Contracts.DAL.Base/
COPY Contracts.Domain.Base/Contracts.Domain.Base.csproj Contracts.Domain.Base/
COPY DAL.App.DTO/DAL.App.DTO.csproj DAL.App.DTO/
COPY DAL.App.EF/DAL.App.EF.csproj DAL.App.EF/
COPY DAL.Base/DAL.Base.csproj DAL.Base/
COPY DAL.Base.EF/DAL.Base.EF.csproj DAL.Base.EF/
COPY Domain.App/Domain.App.csproj Domain.App/
COPY Domain.Base/Domain.Base.csproj Domain.Base/
COPY Extensions.Base/Extensions.Base.csproj Extensions.Base/

RUN dotnet restore API/API.csproj

COPY . .
RUN dotnet publish API/API.csproj -c Release -o /app/publish --no-restore

FROM base AS final
WORKDIR /app
COPY --from=build --chown=appuser:appuser /app/publish .
USER appuser

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD curl -fsS http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "API.dll"]
