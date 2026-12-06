FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo
COPY MS/Directory.Build.props MS/Directory.Build.targets MS/
COPY MS/Infraestrutura/Infraestrutura.csproj MS/Infraestrutura/
COPY MS/Relatorios/Relatorios.csproj MS/Relatorios/
RUN --mount=type=secret,id=ca_local,target=/usr/local/share/ca-certificates/ca-local.crt \
    if [ -f /usr/local/share/ca-certificates/ca-local.crt ]; then update-ca-certificates; fi \
    && dotnet restore MS/Relatorios/Relatorios.csproj
COPY MS/Infraestrutura/ MS/Infraestrutura/
COPY MS/Relatorios/ MS/Relatorios/
RUN dotnet publish MS/Relatorios -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Relatorios.dll"]
