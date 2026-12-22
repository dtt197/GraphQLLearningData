FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/GraphQL.Api/GraphQL.Api.csproj src/GraphQL.Api/
COPY src/Messaging.Contracts/Messaging.Contracts.csproj src/Messaging.Contracts/
COPY protos/ protos/
RUN dotnet restore src/GraphQL.Api/GraphQL.Api.csproj
COPY src/GraphQL.Api/ src/GraphQL.Api/
COPY src/Messaging.Contracts/ src/Messaging.Contracts/
RUN dotnet publish src/GraphQL.Api/GraphQL.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "GraphQL.Api.dll"]