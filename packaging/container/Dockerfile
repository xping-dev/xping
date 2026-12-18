# OCI image for xping. The release workflow builds it from the same self-contained linux binaries it
# signs and attests, placed in the build context as linux-amd64/xping and linux-arm64/xping.
# Nothing is compiled here.
#
# Base: .NET runtime-deps 10.0 (Ubuntu 24.04), pinned by index digest. Dependabot bumps it.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0@sha256:ab9c4d291fcbc3f644254386d417e41e7a49f84f0c8ea44df75fce346709245b

ARG TARGETARCH

# git: xping check diffs against the merge base. ca-certificates: HTTPS to the CI provider's API.
# A CI workspace mounted into the container is owned by another user, so git must not refuse it.
RUN apt-get update \
    && apt-get install -y --no-install-recommends git ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && git config --system --add safe.directory '*'

COPY --chmod=0755 linux-${TARGETARCH}/xping /usr/local/bin/xping

# The non-root user the .NET images ship (UID 1654).
USER app
WORKDIR /workspace

ENTRYPOINT ["xping"]
