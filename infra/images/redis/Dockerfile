# syntax=docker/dockerfile:1.7@sha256:a57df69d0ea827fb7266491f2813635de6f17269be881f696fbfdf2d83dda33e
FROM redis:8.10.3-alpine@sha256:7958cfbb9d152f87dadfbc89f1b0b15938f0b81ff8982feb327476f4911935c3
USER root
# Only scanner-identified vulnerable packages, with versions verified against
# the signed Alpine 3.23 repository. Redis itself remains version 8.10.3.
RUN apk add --no-cache --upgrade \
      libcrypto3=3.5.9-r1 \
      libssl3=3.5.9-r1 \
      zlib=1.4-r0 \
    && apk info -v libcrypto3 libssl3 zlib
LABEL org.opencontainers.image.base.name="docker.io/library/redis:8.10.3-alpine" \
      org.opencontainers.image.base.digest="sha256:7958cfbb9d152f87dadfbc89f1b0b15938f0b81ff8982feb327476f4911935c3" \
      com.commerceflow.remediation="openssl-3.5.9-r1,zlib-1.4-r0"
USER 999:999
