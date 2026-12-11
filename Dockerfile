# Build and publish the ASP.NET Core application.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY StumpScore.Api/StumpScore.Api.csproj StumpScore.Api/
RUN dotnet restore StumpScore.Api/StumpScore.Api.csproj
COPY StumpScore.Api/ StumpScore.Api/
RUN dotnet publish StumpScore.Api/StumpScore.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# Run on the ASP.NET Core runtime image.
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://0.0.0.0:10000
ENV ASPNETCORE_ENVIRONMENT=Production
RUN mkdir -p /var/data && chown -R app:app /var/data
COPY --from=build /app/publish .
USER app
EXPOSE 10000
ENTRYPOINT ["dotnet", "StumpScore.Api.dll"]
