# syntax=docker/dockerfile:1.7@sha256:a57df69d0ea827fb7266491f2813635de6f17269be881f696fbfdf2d83dda33e
# Reviewed OS-only remediation candidate, not an official Microsoft artifact.
# The vendor Go binaries remain unchanged and retain their reported findings.
FROM mcr.microsoft.com/mssql/server@sha256:05644dad1266ca3d445d1e8f6d2ebb9a6a03df9a39376e0f7b48917356dca9d9
USER root
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends --only-upgrade \
      krb5-locales=1.20.1-6ubuntu2.12 \
      libc-bin=2.39-0ubuntu8.12 \
      libc6=2.39-0ubuntu8.12 \
      libc6-dbg=2.39-0ubuntu8.12 \
      libdebuginfod-common=0.190-1.1ubuntu0.2 \
      libdebuginfod1t64=0.190-1.1ubuntu0.2 \
      libdw1t64=0.190-1.1ubuntu0.2 \
      libelf1t64=0.190-1.1ubuntu0.2 \
      libexpat1=2.6.1-2ubuntu0.7 \
      libgssapi-krb5-2=1.20.1-6ubuntu2.12 \
      libk5crypto3=1.20.1-6ubuntu2.12 \
      libkrb5-3=1.20.1-6ubuntu2.12 \
      libkrb5support0=1.20.1-6ubuntu2.12 \
      locales=2.39-0ubuntu8.12 \
      perl-base=5.38.2-3.2ubuntu0.7 \
    && rm -rf /var/lib/apt/lists/*
LABEL org.opencontainers.image.base.name="mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04" \
      org.opencontainers.image.base.digest="sha256:05644dad1266ca3d445d1e8f6d2ebb9a6a03df9a39376e0f7b48917356dca9d9" \
      com.commerceflow.remediation="OS-only; vendor Go findings remain"
USER 10001:10001
