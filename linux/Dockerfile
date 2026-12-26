# From the top of the repository:  docker build -f linux/Dockerfile -t stormkeeper .   (it needs Docker's buildx)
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
COPY --from=build /app /app
COPY linux/start.sh /start.sh
COPY LICENSE /app/
RUN chmod 755 /start.sh /app/StormKeeper
ENV STORMKEEPER_CONTAINER=1
EXPOSE 8770
HEALTHCHECK --interval=60s --timeout=10s --start-period=30s CMD ["/app/StormKeeper", "health"]
STOPSIGNAL SIGTERM
ENTRYPOINT ["/start.sh"]
