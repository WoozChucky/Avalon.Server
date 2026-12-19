# Native acceptance image; the worker runtime will consume the same tools/lock.
FROM python:3.15-slim@sha256:5983850b940f437e4bd323858be75fbdcca783d988d0101e4de0b7f4c56d74f5
COPY src/Server/Avalon.Crashes.Worker/native /native
RUN bash /native/install.sh /opt/avalon-native
ENV PATH="/opt/avalon-native:${PATH}" HOME=/tmp
WORKDIR /repo
USER 65532:65532
