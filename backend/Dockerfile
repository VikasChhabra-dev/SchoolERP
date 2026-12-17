# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY SchoolERP.sln ./
COPY src/SchoolERP.Domain/*.csproj src/SchoolERP.Domain/
COPY src/SchoolERP.Application/*.csproj src/SchoolERP.Application/
COPY src/SchoolERP.Infrastructure/*.csproj src/SchoolERP.Infrastructure/
COPY src/SchoolERP.API/*.csproj src/SchoolERP.API/
COPY tests/SchoolERP.Tests/*.csproj tests/SchoolERP.Tests/
RUN dotnet restore
COPY . .
RUN dotnet publish src/SchoolERP.API -c Release -o /app --no-restore

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
RUN mkdir -p /data/storage && chown app /data/storage
USER app
ENTRYPOINT ["dotnet", "SchoolERP.API.dll"]
