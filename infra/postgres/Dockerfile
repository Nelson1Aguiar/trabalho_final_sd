FROM postgres:17-alpine
COPY databases.sql application_logs.sql /opt/queue-desk/
COPY init-services.sh /docker-entrypoint-initdb.d/01-services.sh
