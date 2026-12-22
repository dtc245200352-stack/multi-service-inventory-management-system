FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d AS build
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY src/Inventory.Contracts/Inventory.Contracts.csproj src/Inventory.Contracts/
COPY src/Inventory.Service/Inventory.Service.csproj src/Inventory.Service/
COPY src/Orders.Service/Orders.Service.csproj src/Orders.Service/
RUN dotnet restore src/Inventory.Service/Inventory.Service.csproj \
 && dotnet restore src/Orders.Service/Orders.Service.csproj
COPY src/ src/
ARG SERVICE
RUN dotnet publish src/${SERVICE}/${SERVICE}.csproj -c Release -o /publish --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4
WORKDIR /app
RUN mkdir /state /shared && chown app:app /state /shared
COPY --from=build /publish/ ./
COPY docker/entrypoint.sh /app/entrypoint.sh
ARG SERVICE
ENV SERVICE=${SERVICE} ContainerNetwork=true DataDirectory=/state
USER app
ENTRYPOINT ["/bin/bash", "/app/entrypoint.sh"]
