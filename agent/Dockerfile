# Build from this directory: docker build agent
FROM alpine:3.25 AS build
RUN apk add --no-cache cmake curl-dev g++ nlohmann-json pcre2-dev pkgconf samurai zlib-dev
WORKDIR /agent
COPY . .
RUN cmake --preset release \
    && cmake --build --preset release \
    && cmake --install build/release --prefix /out --strip

# Alpine has another C library than most systems, so run the tests on it too:
# docker build --target test agent
FROM build AS test
RUN apk add --no-cache git gtest-dev
RUN cmake --preset debug && cmake --build --preset debug && ctest --preset debug

FROM alpine:3.25
RUN apk add --no-cache ca-certificates-bundle libcurl libstdc++ pcre2 tzdata zlib \
    && adduser -S -D -H -u 1654 logwatcher \
    && install -d -o logwatcher /var/lib/logwatcher
COPY --from=build /out/bin/logwatcher-agent /usr/local/bin/

# The same user id as in the .NET images, so that it can read what an app like that writes.
# To read other logs, start it as a user that can, with --user.
USER logwatcher

# Where the config can keep its stateDirectory, so that it's still there in a new container
VOLUME /var/lib/logwatcher

ENTRYPOINT ["logwatcher-agent", "--config", "/etc/logwatcher/logwatcher.json"]
