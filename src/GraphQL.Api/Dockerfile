FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/GraphQL.Api/GraphQL.Api.csproj src/GraphQL.Api/
COPY protos/ protos/
RUN dotnet restore src/GraphQL.Api/GraphQL.Api.csproj
COPY src/GraphQL.Api/ src/GraphQL.Api/
RUN dotnet publish src/GraphQL.Api/GraphQL.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "GraphQL.Api.dll"]