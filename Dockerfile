ARG VERSION=10.0
ARG NODEJS_VERSION=20
ARG FFMPEG_VERSION=8.1.1
ARG WHISPER_VERSION=v1.9.1
ARG WHISPER_MODEL=ggml-small.bin
ARG DISTRO=noble

# The steps are ordered from the least to the most frequently changing, so that a change of the source only
# repeats the publish, and everything that does not have to run on the target platform runs on the build
# platform instead, where it is not emulated.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:${VERSION}-${DISTRO} AS builder
ARG NODEJS_VERSION
WORKDIR /root/
RUN set -eux; \
    apt-get update; \
    apt-get -y install curl gnupg build-essential python3 git; \
    curl -sLo /tmp/nsolid_setup_deb.sh https://deb.nodesource.com/nsolid_setup_deb.sh; \
    chmod 500 /tmp/nsolid_setup_deb.sh; \
    /tmp/nsolid_setup_deb.sh ${NODEJS_VERSION}; \
    apt-get -y install nodejs; \
    node --version; \
    npm version; \
    rm -rf /var/lib/apt/lists/*;
COPY UI/package.json UI/package-lock.json ./UI/
RUN set -eux; \
    cd UI; \
    npm ci;
ARG TARGETARCH
COPY Arcadeia.csproj ./
RUN dotnet restore -a $TARGETARCH ./Arcadeia.csproj;
COPY ./ ./
RUN dotnet publish -a $TARGETARCH ./Arcadeia.csproj --no-restore --configuration Release -o /app;

FROM mwader/static-ffmpeg:${FFMPEG_VERSION}-${TARGETARCH} AS ffmpeg

# Built on the build platform and cross-compiled when the target differs, which besides being many times
# faster than compiling under emulation, keeps the instruction set of the emulated processor out of the binary.
FROM --platform=$BUILDPLATFORM ubuntu:${DISTRO} AS whisper
ARG WHISPER_VERSION
ARG TARGETARCH
RUN set -eux; \
    apt-get update; \
    apt-get -y install --no-install-recommends git build-essential cmake ca-certificates; \
    CROSS=""; \
    if [ "$(dpkg --print-architecture)" != "$TARGETARCH" ]; then \
        case "$TARGETARCH" in \
            amd64) PROCESSOR=x86_64; PACKAGE=x86-64;; \
            arm64) PROCESSOR=aarch64; PACKAGE=aarch64;; \
            *) echo "Unsupported architecture: $TARGETARCH"; exit 1;; \
        esac; \
        apt-get -y install --no-install-recommends gcc-$PACKAGE-linux-gnu g++-$PACKAGE-linux-gnu; \
        CROSS="-DCMAKE_SYSTEM_NAME=Linux -DCMAKE_SYSTEM_PROCESSOR=$PROCESSOR -DCMAKE_C_COMPILER=$PROCESSOR-linux-gnu-gcc -DCMAKE_CXX_COMPILER=$PROCESSOR-linux-gnu-g++ -DGGML_NATIVE=OFF"; \
    fi; \
    git clone --depth 1 --branch ${WHISPER_VERSION} https://github.com/ggml-org/whisper.cpp.git /whisper.cpp; \
    cmake -S /whisper.cpp -B /whisper.cpp/build -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF $CROSS; \
    cmake --build /whisper.cpp/build --config Release -j"$(nproc)"; \
    rm -rf /var/lib/apt/lists/*;

# The model is the same for every platform, so it is downloaded once.
FROM --platform=$BUILDPLATFORM ubuntu:${DISTRO} AS model
ARG WHISPER_MODEL
RUN set -eux; \
    apt-get update; \
    apt-get -y install --no-install-recommends curl ca-certificates; \
    mkdir /model; \
    curl -fsSLo /model/${WHISPER_MODEL} https://huggingface.co/ggerganov/whisper.cpp/resolve/main/${WHISPER_MODEL}; \
    rm -rf /var/lib/apt/lists/*;

# The places the locations of the photos and the videos are named after, of GeoNames, which are the same
# for every platform too.
FROM --platform=$BUILDPLATFORM ubuntu:${DISTRO} AS places
RUN set -eux; \
    apt-get update; \
    apt-get -y install --no-install-recommends curl ca-certificates unzip; \
    mkdir /places; \
    curl -fsSLo /tmp/cities500.zip https://download.geonames.org/export/dump/cities500.zip; \
    unzip /tmp/cities500.zip cities500.txt -d /places; \
    curl -fsSLo /places/admin1CodesASCII.txt https://download.geonames.org/export/dump/admin1CodesASCII.txt; \
    curl -fsSLo /places/countryInfo.txt https://download.geonames.org/export/dump/countryInfo.txt; \
    test -s /places/cities500.txt; \
    rm -rf /tmp/cities500.zip /var/lib/apt/lists/*;

FROM mcr.microsoft.com/dotnet/aspnet:${VERSION}-${DISTRO}
ARG TARGETARCH
ENV DEBIAN_FRONTEND=noninteractive
LABEL org.opencontainers.image.architecture=$TARGETARCH
# The packages come first as they are by far the slowest step under emulation and only depend on the base image.
RUN set -eux; \
    dpkg --print-architecture; \
    apt-get update; \
    apt-get install -y --no-install-recommends \
                    curl \
                    sqlite3 \
                    net-tools \
                    iputils-ping \
                    cifs-utils \
                    nfs-common \
                    python3-full \
                    python3-pip \
                    ca-certificates \
                    libgomp1 \
                    software-properties-common; \
    pip install --break-system-packages -U "yt-dlp[default,curl-cffi]"; \
    mkdir -p /Network /Uploads; \
    dpkg -l; \
    yt-dlp --version; \
    apt-get clean; \
    rm -rf /var/lib/apt/lists/*;
COPY --link --from=ffmpeg /ffmpeg /ffprobe /usr/bin/
COPY --link --from=whisper /whisper.cpp/build/bin/whisper-cli /usr/bin/
COPY --link --from=model /model/ /usr/share/whisper/
COPY --link --from=places /places/ /usr/share/geonames/
RUN set -eux; \
    ffmpeg -version; \
    whisper-cli --version;
COPY --from=builder /app /var/lib/app/
COPY entrypoint.sh /

EXPOSE 8080
ENTRYPOINT ["/entrypoint.sh"]
CMD ["-D", "FOREGROUND"]
