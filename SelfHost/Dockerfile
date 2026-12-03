FROM node:24-bookworm-slim AS client
WORKDIR /src/SIOnline
COPY SIOnline/package.json SIOnline/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY SIOnline/ ./
RUN npm run build-prod

FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
COPY SI/ SI/
COPY SelfHost/ SelfHost/
RUN dotnet publish SelfHost/SelfHost.csproj -c Release -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/ ./
COPY --from=client /src/SIOnline/dist/ /app/client/dist/
COPY --from=client /src/SIOnline/assets/ /app/client/assets/
COPY --from=client /src/SIOnline/LICENSE /app/licenses/SIOnline-GPLv3.txt
COPY LICENSE /app/licenses/SelfHost-MIT.txt
COPY SI/LICENSE /app/licenses/SI-MIT.txt
ENV ASPNETCORE_URLS=http://+:8080 \
    ClientPath=/app/client/dist \
    DOTNET_EnableDiagnostics=0
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=20s --retries=3 \
    CMD curl --fail --silent --show-error http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["dotnet", "SelfHost.dll"]
