FROM mcr.microsoft.com/dotnet/sdk:10.0.403 AS build
WORKDIR /src
COPY Ledger.csproj ./
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0.14
# Npgsql probes GSSAPI; without this the runtime logs a scary (harmless) loader error.
RUN apt-get update \
 && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
 && rm -rf /var/lib/apt/lists/* \
 && groupadd -r appuser && useradd -r -g appuser -m appuser && mkdir -p /app && chown -R appuser:appuser /app
WORKDIR /app
COPY --from=build --chown=appuser:appuser /app .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
USER appuser
ENTRYPOINT ["dotnet", "Ledger.dll"]
