FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo
COPY Services/Directory.Build.props Services/Directory.Build.targets Services/
COPY Services/Infrastructure/Infrastructure.csproj Services/Infrastructure/
COPY Services/Users/Users.csproj Services/Users/
RUN --mount=type=secret,id=local_ca,target=/usr/local/share/ca-certificates/ca-local.crt \
    if [ -f /usr/local/share/ca-certificates/ca-local.crt ]; then update-ca-certificates; fi \
    && dotnet restore Services/Users/Users.csproj
COPY Services/Infrastructure/ Services/Infrastructure/
COPY Services/Users/ Services/Users/
RUN dotnet publish Services/Users -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Users.dll"]
