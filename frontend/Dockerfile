FROM node:22-alpine AS assets
WORKDIR /build
COPY package*.json ./
RUN --mount=type=secret,id=local_ca,target=/etc/ca-local.crt \
    if [ -f /etc/ca-local.crt ]; then export NODE_EXTRA_CA_CERTS=/etc/ca-local.crt; fi \
    && npm ci --include=dev

FROM nginxinc/nginx-unprivileged:stable-alpine
USER root
RUN mkdir -p /usr/share/nginx/html/config && chown 101:101 /usr/share/nginx/html/config
USER 101
ENV NGINX_ENVSUBST_OUTPUT_DIR=/usr/share/nginx/html/config
COPY endpoints.json.template /etc/nginx/templates/endpoints.json.template
COPY public/ /usr/share/nginx/html/
COPY --from=assets /build/node_modules/socket.io-client/dist/socket.io.min.js /usr/share/nginx/html/socket.io.min.js
EXPOSE 8080
