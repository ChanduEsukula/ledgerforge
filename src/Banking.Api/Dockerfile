FROM node:22-alpine AS frontend-build
WORKDIR /frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Banking.sln ./
COPY src/Banking.Api/Banking.Api.csproj src/Banking.Api/
COPY src/Banking.Application/Banking.Application.csproj src/Banking.Application/
COPY src/Banking.Domain/Banking.Domain.csproj src/Banking.Domain/
COPY src/Banking.Infrastructure/Banking.Infrastructure.csproj src/Banking.Infrastructure/
RUN dotnet restore src/Banking.Api/Banking.Api.csproj
COPY src/ src/
RUN dotnet publish src/Banking.Api/Banking.Api.csproj -c Release -o /app/publish --no-restore

FROM runtime AS final
WORKDIR /app
COPY --from=build /app/publish .
COPY --from=frontend-build /frontend/dist ./wwwroot
USER $APP_UID
ENTRYPOINT ["dotnet", "Banking.Api.dll"]

