FROM node:22-alpine
ENV NODE_ENV=production
WORKDIR /app
COPY package*.json ./
RUN --mount=type=secret,id=ca_local,target=/etc/ca-local.crt \
    if [ -f /etc/ca-local.crt ]; then export NODE_EXTRA_CA_CERTS=/etc/ca-local.crt; fi \
    && npm ci --omit=dev
COPY server.js .
COPY public/ public/
USER node
EXPOSE 8080
CMD ["node", "server.js"]
