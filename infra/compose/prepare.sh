#!/bin/sh
set -eu
umask 077
case "$CF_PROFILE" in Atomic|Distributed) ;; *) exit 1 ;; esac
test -s /source/deployment-id
for host in api web gateway inventory payments notifications sql redis rabbitmq operator; do
    target="/target/$host"
    # Refuse to overwrite a material volume belonging to another deployment.
    if test -f "$target/deployment-id"; then cmp -s /source/deployment-id "$target/deployment-id"; fi
    if test -f "$target/profile"; then test "$(cat "$target/profile")" = "$CF_PROFILE"; fi
    cp /source/deployment-id "$target/deployment-id"
    printf '%s' "$CF_PROFILE" > "$target/profile"
    mkdir -p "$target/trust" "$target/tls"
    cp /source/trust/ca.crt "$target/trust/ca.crt"
    case "$host" in
        api|web|gateway|inventory|payments|notifications)
            folder="$host"
            case "$host" in api|web|gateway) folder="$host-$CF_PROFILE" ;; esac
            mkdir -p "$target/secrets"
            cp /source/secrets/"$folder"/* "$target/secrets/"
            cp /source/tls/"$host.pfx" "$target/tls/service.pfx"
            uid=1654; gid=1654 ;;
        sql)
            cp /source/operator/sa-password "$target/sa-password"
            cp /source/tls/sql.crt /source/tls/sql.key "$target/tls/"
            uid=10001; gid=10001 ;;
        redis|rabbitmq)
            cp /source/tls/"$host.crt" /source/tls/"$host.key" "$target/tls/"
            if test "$host" = redis; then cp /source/redis/users.acl "$target/users.acl"; else cp /source/rabbitmq/definitions.json "$target/definitions.json"; fi
            uid=999; gid=999 ;;
        operator)
            mkdir -p "$target/operator"
            cp /source/operator/* "$target/operator/"
            uid=1654; gid=1654 ;;
    esac
    chown -R "$uid:$gid" "$target"
    find "$target" -type d -exec chmod 700 {} +
    find "$target" -type f -exec chmod 600 {} +
done

chown 10001:10001 /storage/sql-data /storage/sql-backups
chmod 770 /storage/sql-data /storage/sql-backups
