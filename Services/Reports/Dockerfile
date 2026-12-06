FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo
COPY Services/Directory.Build.props Services/Directory.Build.targets Services/
COPY Services/Infrastructure/Infrastructure.csproj Services/Infrastructure/
COPY Services/Reports/Reports.csproj Services/Reports/
RUN --mount=type=secret,id=local_ca,target=/usr/local/share/ca-certificates/ca-local.crt \
    if [ -f /usr/local/share/ca-certificates/ca-local.crt ]; then update-ca-certificates; fi \
    && dotnet restore Services/Reports/Reports.csproj
COPY Services/Infrastructure/ Services/Infrastructure/
COPY Services/Reports/ Services/Reports/
RUN dotnet publish Services/Reports -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Reports.dll"]
