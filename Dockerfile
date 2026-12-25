# One image with the API and the built React app. Build: docker build -t money-transfer .

# 1. Build the React app
FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ .
RUN npm run build

# 2. Build the .NET API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json ./
COPY src/MoneyTransfer.Api/MoneyTransfer.Api.csproj src/MoneyTransfer.Api/
RUN dotnet restore src/MoneyTransfer.Api/MoneyTransfer.Api.csproj
COPY src/ src/
RUN dotnet publish src/MoneyTransfer.Api/MoneyTransfer.Api.csproj -c Release -o /app --no-restore

# 3. Small runtime image, running as a non-root user
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "MoneyTransfer.Api.dll"]
