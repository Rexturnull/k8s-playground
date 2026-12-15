FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY K8sDemoApp.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# Image version baked in at build time: --build-arg APP_VERSION=$(git rev-parse --short HEAD)
ARG APP_VERSION=dev
ENV APP_VERSION=$APP_VERSION

# MESSAGE / USERNAME / PASSWORD are not set here. Kubelet injects them into the
# running container at Pod start-up, based on each Pod's env block (see k8s/po*.yaml,
# k8s/deploy*.yaml). This image never knows their values.

# .NET images listen on 8080 as a non-root user by default
EXPOSE 8080
ENTRYPOINT ["dotnet", "K8sDemoApp.dll"]
