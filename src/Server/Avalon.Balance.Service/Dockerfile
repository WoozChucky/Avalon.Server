FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
# Ubuntu's fixes published since Microsoft built the base image, so the image scan (dotnet-pr.yml) does not wait on
# its rebuild; and no pebble, the Ubuntu base's service manager: nothing here runs it (the entrypoint is dotnet), and
# its Go code had fixable HIGH CVEs (2026-12).
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get upgrade -y --no-install-recommends \
    && rm -rf /var/lib/apt/lists/* /usr/bin/pebble
EXPOSE 8080
WORKDIR /app
COPY ./out/ .
# The base image's non-root user (1654); the charts run it as that user too.
USER $APP_UID
ENTRYPOINT ["dotnet", "Avalon.Balance.Service.dll"]
