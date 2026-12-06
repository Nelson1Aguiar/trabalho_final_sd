FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo
COPY MS/Directory.Build.props MS/Directory.Build.targets MS/
COPY MS/Infraestrutura/Infraestrutura.csproj MS/Infraestrutura/
COPY MS/Atendimentos/Atendimentos.csproj MS/Atendimentos/
RUN --mount=type=secret,id=ca_local,target=/usr/local/share/ca-certificates/ca-local.crt \
    if [ -f /usr/local/share/ca-certificates/ca-local.crt ]; then update-ca-certificates; fi \
    && dotnet restore MS/Atendimentos/Atendimentos.csproj
COPY MS/Infraestrutura/ MS/Infraestrutura/
COPY MS/Contratos/ MS/Contratos/
COPY MS/Atendimentos/ MS/Atendimentos/
RUN dotnet publish MS/Atendimentos -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Atendimentos.dll"]
