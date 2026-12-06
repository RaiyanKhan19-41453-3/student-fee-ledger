FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Ledger.csproj ./
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN groupadd -r appuser && useradd -r -g appuser -m appuser && mkdir -p /app && chown -R appuser:appuser /app
WORKDIR /app
COPY --from=build --chown=appuser:appuser /app .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
USER appuser
ENTRYPOINT ["dotnet", "Ledger.dll"]
