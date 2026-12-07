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
COPY --from=assets /build/node_modules/@fontsource-variable/dm-sans/files/dm-sans-latin-wght-normal.woff2 /usr/share/nginx/html/fonts/dm-sans.woff2
COPY --from=assets /build/node_modules/@fontsource-variable/bricolage-grotesque/files/bricolage-grotesque-latin-wght-normal.woff2 /usr/share/nginx/html/fonts/bricolage.woff2
COPY --from=assets /build/node_modules/@phosphor-icons/web/src/regular/Phosphor.woff2 /build/node_modules/@phosphor-icons/web/src/regular/style.css /usr/share/nginx/html/fonts/icons/
COPY --from=assets /build/node_modules/@fontsource-variable/dm-sans/LICENSE /usr/share/nginx/html/fonts/DM-Sans-LICENSE
COPY --from=assets /build/node_modules/@fontsource-variable/bricolage-grotesque/LICENSE /usr/share/nginx/html/fonts/Bricolage-LICENSE
COPY --from=assets /build/node_modules/@phosphor-icons/web/LICENSE /usr/share/nginx/html/fonts/icons/LICENSE
EXPOSE 8080
