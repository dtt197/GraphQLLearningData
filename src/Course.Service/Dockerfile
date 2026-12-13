FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Course.Service/Course.Service.csproj src/Course.Service/
COPY protos/ protos/
RUN dotnet restore src/Course.Service/Course.Service.csproj
COPY src/Course.Service/ src/Course.Service/
RUN dotnet publish src/Course.Service/Course.Service.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Course.Service.dll"]