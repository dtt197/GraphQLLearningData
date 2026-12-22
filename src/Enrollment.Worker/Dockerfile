FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Enrollment.Worker/Enrollment.Worker.csproj src/Enrollment.Worker/
COPY src/Messaging.Contracts/Messaging.Contracts.csproj src/Messaging.Contracts/
COPY protos/ protos/
RUN dotnet restore src/Enrollment.Worker/Enrollment.Worker.csproj
COPY src/Enrollment.Worker/ src/Enrollment.Worker/
COPY src/Messaging.Contracts/ src/Messaging.Contracts/
RUN dotnet publish src/Enrollment.Worker/Enrollment.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Enrollment.Worker.dll"]