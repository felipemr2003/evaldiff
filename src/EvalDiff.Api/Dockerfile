# Stage 1: Restore & publish .NET 10 API with Central Package Management
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution/build metadata and project files first for optimal Docker layer caching
COPY Directory.Build.props Directory.Packages.props ./
COPY src/EvalDiff.Domain/EvalDiff.Domain.csproj src/EvalDiff.Domain/
COPY src/EvalDiff.Application/EvalDiff.Application.csproj src/EvalDiff.Application/
COPY src/EvalDiff.Infrastructure/EvalDiff.Infrastructure.csproj src/EvalDiff.Infrastructure/
COPY src/EvalDiff.Api/EvalDiff.Api.csproj src/EvalDiff.Api/

RUN dotnet restore src/EvalDiff.Api/EvalDiff.Api.csproj

# Copy source code and publish
COPY src/EvalDiff.Domain/ src/EvalDiff.Domain/
COPY src/EvalDiff.Application/ src/EvalDiff.Application/
COPY src/EvalDiff.Infrastructure/ src/EvalDiff.Infrastructure/
COPY src/EvalDiff.Api/ src/EvalDiff.Api/

RUN dotnet publish src/EvalDiff.Api/EvalDiff.Api.csproj \
    -c Release \
    --no-restore \
    -o /app/publish \
    /p:UseAppHost=false

# Stage 2: Minimal non-root ASP.NET Core 10 runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0

# Keep binaries owned by root:root (0755/0644) so runtime non-root USER $APP_UID cannot tamper with assemblies
COPY --from=build /app/publish ./

USER $APP_UID
EXPOSE 8080

# Zero-curl built-in CLI probe invokes Program.cs --healthcheck against http://127.0.0.1:8080/health
HEALTHCHECK --interval=15s --timeout=5s --start-period=20s --retries=3 \
    CMD ["dotnet", "EvalDiff.Api.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "EvalDiff.Api.dll"]
