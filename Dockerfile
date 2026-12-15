# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Nexus.slnx ./
COPY src/Nexus.Domain/Nexus.Domain.csproj src/Nexus.Domain/
COPY src/Nexus.Application/Nexus.Application.csproj src/Nexus.Application/
COPY src/Nexus.Infrastructure/Nexus.Infrastructure.csproj src/Nexus.Infrastructure/
COPY src/Nexus.Api/Nexus.Api.csproj src/Nexus.Api/
# linux-x64 only: keeps the native libvips for other platforms out of the image.
RUN dotnet restore src/Nexus.Api/Nexus.Api.csproj -r linux-x64
COPY src/ src/
RUN dotnet publish src/Nexus.Api/Nexus.Api.csproj -c Release -r linux-x64 --self-contained false -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Nexus.Api.dll"]
