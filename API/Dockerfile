FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo/API
COPY API/API.csproj .
RUN --mount=type=secret,id=local_ca,target=/usr/local/share/ca-certificates/ca-local.crt \
    if [ -f /usr/local/share/ca-certificates/ca-local.crt ]; then update-ca-certificates; fi \
    && dotnet restore API.csproj
COPY Services/Infrastructure/ApplicationLogging.cs /repo/Services/Infrastructure/ApplicationLogging.cs
COPY API/ .
RUN dotnet publish API.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "API.dll"]
