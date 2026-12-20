FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /app
COPY proto/ ./proto/
COPY booking-service/*.csproj ./booking-service/
RUN dotnet restore ./booking-service/booking-service.csproj
COPY booking-service/ ./booking-service/
RUN dotnet publish ./booking-service/booking-service.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "booking-service.dll"]