FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["AircraftTurnsPerformance/AircraftTurnsPerformance.csproj", "AircraftTurnsPerformance/"]
COPY ["AircraftTurnsPerformance.Application/AircraftTurnsPerformance.Application.csproj", "AircraftTurnsPerformance.Application/"]
COPY ["AircraftTurnsPerformance.Domain/AircraftTurnsPerformance.Domain.csproj", "AircraftTurnsPerformance.Domain/"]
RUN dotnet restore "AircraftTurnsPerformance/AircraftTurnsPerformance.csproj"

COPY . .
WORKDIR /src/AircraftTurnsPerformance
RUN dotnet publish "AircraftTurnsPerformance.csproj" --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "AircraftTurnsPerformance.dll"]
