FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Analytics.Worker/Analytics.Worker.csproj src/Analytics.Worker/
COPY src/Messaging.Contracts/Messaging.Contracts.csproj src/Messaging.Contracts/
RUN dotnet restore src/Analytics.Worker/Analytics.Worker.csproj
COPY src/Analytics.Worker/ src/Analytics.Worker/
COPY src/Messaging.Contracts/ src/Messaging.Contracts/
RUN dotnet publish src/Analytics.Worker/Analytics.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Analytics.Worker.dll"]