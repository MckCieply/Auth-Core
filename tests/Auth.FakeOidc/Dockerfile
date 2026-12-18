# syntax=docker/dockerfile:1
# The fake OpenID provider of spec 0011, for the end-to-end stack only (tests/Auth.FakeOidc/compose.yml builds it). Never shipped.
# Build from the repository root; this folder's Dockerfile.dockerignore replaces the root .dockerignore, which leaves tests/ out:
#   docker build -f tests/Auth.FakeOidc/Dockerfile -t auth-core-fake-oidc:local .
#
# The base images are the server's (src/Auth.Server/Dockerfile), pinned by the same digests: update them together.

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:1c547a334138af68cb39bc40ac7cb312d805818994691ac7bd4548340947a0fa AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY tests/Auth.FakeOidc/Auth.FakeOidc.csproj tests/Auth.FakeOidc/
RUN dotnet restore tests/Auth.FakeOidc/Auth.FakeOidc.csproj

COPY tests/Auth.FakeOidc/ tests/Auth.FakeOidc/
RUN dotnet publish tests/Auth.FakeOidc/Auth.FakeOidc.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb AS runtime
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8099
EXPOSE 8099

# Chiseled images ship a non-root "app" user; run as it explicitly.
USER $APP_UID
ENTRYPOINT ["dotnet", "Auth.FakeOidc.dll"]
