# Native acceptance image; the worker runtime will consume the same tools/lock.
FROM python:3.15-slim@sha256:edf7a1601bb0a16398470e692a3461bd80d83507b1ca2b7a2715382d867478b4
COPY src/Server/Avalon.Crashes.Worker/native /native
RUN bash /native/install.sh /opt/avalon-native
ENV PATH="/opt/avalon-native:${PATH}" HOME=/tmp
WORKDIR /repo
USER 65532:65532
