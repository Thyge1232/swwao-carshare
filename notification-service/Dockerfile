FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /app
COPY proto/ ./proto/
COPY notification-service/*.csproj ./notification-service/
RUN dotnet restore ./notification-service/notification-service.csproj
COPY notification-service/ ./notification-service/
RUN dotnet publish ./notification-service/notification-service.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "notification-service.dll"]