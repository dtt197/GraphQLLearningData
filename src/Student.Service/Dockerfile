FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Student.Service/Student.Service.csproj src/Student.Service/
COPY protos/ protos/
RUN dotnet restore src/Student.Service/Student.Service.csproj
COPY src/Student.Service/ src/Student.Service/
RUN dotnet publish src/Student.Service/Student.Service.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Student.Service.dll"]