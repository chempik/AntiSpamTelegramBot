FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER app
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Antispam.csproj", "."]
RUN dotnet restore "./Antispam.csproj"
COPY . .
WORKDIR "/src"
RUN dotnet build "./Antispam.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Antispam.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false
RUN mv /app/publish/data /app/publish/data_init

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
RUN mkdir /app/data && chown -R app:app /app/data
ENTRYPOINT ["dotnet", "Antispam.dll"]
