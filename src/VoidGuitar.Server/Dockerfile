FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props NuGet.Config ./
COPY src/VoidGuitar.Core/ src/VoidGuitar.Core/
COPY src/VoidGuitar.Storage/ src/VoidGuitar.Storage/
COPY src/VoidGuitar.Server/ src/VoidGuitar.Server/
RUN dotnet publish src/VoidGuitar.Server -c Release -o /publish -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "VoidGuitar.Server.dll"]
