# syntax=docker/dockerfile:1
# Build from the repository root (the version and the commit come in as build arguments, because .git is not in the build
# context; the release uses the tag and `git rev-parse HEAD`):
#   docker build -f src/Auth.Server/Dockerfile \
#     --build-arg VERSION=0.1.0 --build-arg REVISION="$(git rev-parse HEAD)" \
#     -t ghcr.io/mckcieply/auth-core:0.1.0 .
#
# Both base images are pinned by digest: the tag says which release, the digest says which bytes, so the image cannot change under
# the tag. Updating them is a deliberate commit (docker buildx imagetools inspect <image:tag> prints the index digest).

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:1c547a334138af68cb39bc40ac7cb312d805818994691ac7bd4548340947a0fa AS build
WORKDIR /src

# Restore first, from project files only, so the package layer is cached until a dependency changes.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Auth.Infrastructure/Auth.Infrastructure.csproj src/Auth.Infrastructure/
COPY src/Auth.Server/Auth.Server.csproj src/Auth.Server/
RUN dotnet restore src/Auth.Server/Auth.Server.csproj

COPY src/ src/
RUN dotnet publish src/Auth.Server/Auth.Server.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb AS runtime
ARG VERSION=dev
ARG REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/MckCieply/Auth-Core" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.licenses="BUSL-1.1" \
      org.opencontainers.image.revision="${REVISION}"
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Chiseled images ship a non-root "app" user; run as it explicitly.
USER $APP_UID
ENTRYPOINT ["dotnet", "Auth.Server.dll"]
