# Etapa 1: Build Frontend React + Vite
FROM node:22-alpine AS frontend-build
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# Etapa 2: Build Backend .NET 9
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS backend-build
WORKDIR /src/backend
COPY backend/ ./
RUN dotnet publish AsistenteNegocios.Api/AsistenteNegocios.Api.csproj -c Release -o /app/publish

# Etapa 3: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV TZ=America/Caracas
COPY --from=backend-build /app/publish ./
COPY --from=frontend-build /src/frontend/dist ./wwwroot
EXPOSE 8080
ENTRYPOINT ["dotnet", "AsistenteNegocios.Api.dll"]
