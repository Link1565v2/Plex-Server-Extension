# From the top of the repository:  docker build -f linux/Dockerfile -t stormkeeper .   (it needs Docker's buildx)
# .github/workflows/docker-image.yml builds the ready-made one for each release.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /code
COPY linux/StormKeeper.Linux.csproj linux/
RUN dotnet restore linux/StormKeeper.Linux.csproj -a $TARGETARCH
COPY src/ src/
COPY linux/ linux/
COPY branding/stormkeeper-mark.svg branding/
RUN dotnet publish linux/StormKeeper.Linux.csproj -c Release -a $TARGETARCH --no-restore --self-contained false -p:DebugType=none -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# (what start.sh and the schedules need; the build stops here if the base image ever loses them)
RUN test -d /usr/share/zoneinfo/Europe && command -v setpriv
# (for Stereo Sound)
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg && rm -rf /var/lib/apt/lists/*
# (what's in here besides StormKeeper and .NET is Ubuntu's, FFmpeg and its libraries among it: where the source of each is, as
# their licences ask. Launchpad keeps every version)
RUN mkdir /licences && { echo "The programs in this image besides StormKeeper and .NET are Ubuntu's, unchanged. FFmpeg and some of its libraries are under the GNU GPL."; \
    echo "Their licences are in /usr/share/doc/<package>/copyright, and the source of each, in exactly the version that's here, is at:"; echo; \
    dpkg-query -W -f '${source:Package} ${source:Version}\n' | sort -u | sed 's|^\([^ ]*\) \(.*\)$|https://launchpad.net/ubuntu/+source/\1/\2|'; } > /licences/SOURCES.txt && grep -q '/+source/ffmpeg/' /licences/SOURCES.txt
COPY --from=build /app /app
COPY linux/start.sh /start.sh
COPY LICENSE /app/
COPY LICENSE /licences/StormKeeper.txt
RUN chmod 755 /start.sh /app/StormKeeper
LABEL org.opencontainers.image.title="StormKeeper" \
      org.opencontainers.image.description="Backups and clear stereo sound for a Plex Media Server that's in Docker" \
      org.opencontainers.image.source="https://github.com/Link1565v2/StormKeeper-Public" \
      org.opencontainers.image.documentation="https://github.com/Link1565v2/StormKeeper-Public/blob/main/linux/README.md"
ENV STORMKEEPER_CONTAINER=1
EXPOSE 8770
HEALTHCHECK --interval=60s --timeout=10s --start-period=30s CMD ["/app/StormKeeper", "health"]
STOPSIGNAL SIGTERM
ENTRYPOINT ["/start.sh"]
