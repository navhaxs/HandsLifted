# PocketBase for the VisionScreens web portal dev environment.
# PocketBase publishes a single static binary (no official Docker image), so we download a pinned release.
# Check https://github.com/pocketbase/pocketbase/releases and bump PB_VERSION deliberately; the Go binary is self-contained.
FROM alpine:3.20

ARG PB_VERSION=0.28.4
ARG TARGETARCH=amd64

RUN apk add --no-cache ca-certificates unzip wget \
 && wget -q -O /tmp/pb.zip "https://github.com/pocketbase/pocketbase/releases/download/v${PB_VERSION}/pocketbase_${PB_VERSION}_linux_${TARGETARCH}.zip" \
 && unzip -q /tmp/pb.zip -d /pb \
 && rm /tmp/pb.zip \
 && chmod +x /pb/pocketbase

EXPOSE 8090
VOLUME ["/pb/pb_data", "/pb/pb_migrations", "/pb/pb_public"]

CMD ["/pb/pocketbase", "serve", "--http=0.0.0.0:8090"]
