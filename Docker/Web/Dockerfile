FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

ENV DEBIAN_FRONTEND=noninteractive

RUN apt-get update \
    && apt-get install -y --no-install-recommends python3 python-is-python3 ca-certificates \
    && rm -rf /var/lib/apt/lists/*

RUN dotnet workload install wasm-tools

COPY ./Directory.Packages.props ./
COPY ./EconomicEvaluation.Client/EconomicEvaluation.Client.csproj ./EconomicEvaluation.Client/
COPY ./EconomicEvaluation.Client.Browser/EconomicEvaluation.Client.Browser.csproj ./EconomicEvaluation.Client.Browser/

RUN dotnet restore ./EconomicEvaluation.Client.Browser/EconomicEvaluation.Client.Browser.csproj

COPY . .

RUN dotnet publish ./EconomicEvaluation.Client.Browser/EconomicEvaluation.Client.Browser.csproj -c Release -o /app/publish /p:UseAppHost=false

# 编译带 ngx_brotli 模块的 nginx，用于替换官方镜像中的二进制。
# 目的：直接分发 .NET publish 生成的 .br 预压缩文件（brotli_static），首屏体积比 gzip 再小约 20%。
# 以 nginx:1.27-alpine 自身为编译基座：musl/pcre2/zlib 版本与运行时镜像完全一致，且无需额外拉取 alpine 基础镜像。
# 部署环境无法直连 github.com，默认经 gh-proxy.com 镜像拉取源码；
# 如有自建镜像或内网源，可用 --build-arg GITHUB_PROXY=... 覆盖。
FROM nginx:1.27-alpine AS nginx-brotli-build
ARG NGINX_VERSION=1.27.5
ARG GITHUB_PROXY=https://gh-proxy.com/https://github.com
ARG BROTLI_VERSION=v1.1.0

# ngx_brotli 要求先用 CMake 将 brotli 静态库（libbrotlienc/libbrotlicommon）构建到 deps/brotli/out，
# 再编译 nginx（模块链接脚本以 -Ldeps/brotli/out 查找）。不使用 -march=native，保证构建机与运行机 CPU 不同也可用。
RUN apk add --no-cache build-base cmake wget pcre2-dev zlib-dev \
    && wget -q "https://nginx.org/download/nginx-${NGINX_VERSION}.tar.gz" -O /tmp/nginx.tar.gz \
    && tar -xzf /tmp/nginx.tar.gz -C /tmp \
    && wget -q "${GITHUB_PROXY}/google/ngx_brotli/archive/refs/heads/master.tar.gz" -O /tmp/ngx_brotli.tar.gz \
    && mkdir -p /tmp/ngx_brotli \
    && tar -xzf /tmp/ngx_brotli.tar.gz -C /tmp/ngx_brotli --strip-components=1 \
    && wget -q "${GITHUB_PROXY}/google/brotli/archive/refs/tags/${BROTLI_VERSION}.tar.gz" -O /tmp/brotli.tar.gz \
    && mkdir -p /tmp/ngx_brotli/deps/brotli \
    && tar -xzf /tmp/brotli.tar.gz -C /tmp/ngx_brotli/deps/brotli --strip-components=1 \
    && cd /tmp/ngx_brotli/deps/brotli \
    && mkdir -p out && cd out \
    && cmake -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF .. >/dev/null \
    && cmake --build . --config Release --target brotlienc \
    && cd "/tmp/nginx-${NGINX_VERSION}" \
    && ./configure \
        --prefix=/etc/nginx \
        --sbin-path=/usr/sbin/nginx \
        --conf-path=/etc/nginx/nginx.conf \
        --error-log-path=/var/log/nginx/error.log \
        --pid-path=/run/nginx.pid \
        --lock-path=/run/nginx.lock \
        --http-client-body-temp-path=/var/cache/nginx/client_temp \
        --http-proxy-temp-path=/var/cache/nginx/proxy_temp \
        --http-fastcgi-temp-path=/var/cache/nginx/fastcgi_temp \
        --http-uwsgi-temp-path=/var/cache/nginx/uwsgi_temp \
        --http-scgi-temp-path=/var/cache/nginx/scgi_temp \
        --user=nginx \
        --group=nginx \
        --with-http_gzip_static_module \
        --add-module=/tmp/ngx_brotli \
    && make -j"$(nproc)" \
    && cp objs/nginx /tmp/nginx-brotli \
    && /tmp/nginx-brotli -v

# 如后续需要在容器内终止 TLS，须在此 configure 中追加 --with-http_ssl_module 后重新构建

FROM nginx:1.27-alpine

COPY --from=nginx-brotli-build /tmp/nginx-brotli /usr/sbin/nginx
RUN /usr/sbin/nginx -v

COPY --from=build /app/publish/wwwroot/ /usr/share/nginx/html/
COPY ./Docker/Web/nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY ./Docker/Web/docker-entrypoint.d/ /docker-entrypoint.d/

RUN chmod +x /docker-entrypoint.d/*.sh

EXPOSE 80
