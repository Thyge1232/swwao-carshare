FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /app
COPY proto/ ./proto/
COPY payment-service/*.csproj ./payment-service/
RUN dotnet restore ./payment-service/payment-service.csproj
COPY payment-service/ ./payment-service/
RUN dotnet publish ./payment-service/payment-service.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "payment-service.dll"]