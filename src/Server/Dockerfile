FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Server/Server.csproj src/Server/
RUN dotnet restore src/Server/Server.csproj

COPY src/Contracts/ src/Contracts/
COPY src/Server/ src/Server/
RUN dotnet publish src/Server/Server.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 5000
ENTRYPOINT ["dotnet", "Server.dll"]
