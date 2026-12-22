#!/bin/bash
set -euo pipefail
umask 077

if [[ ${1:-} == health ]]; then
    case "$SERVICE" in
        Inventory.Service) port=5181; path=/health ;;
        Orders.Service) port=5180; path=/health/ready ;;
        *) exit 1 ;;
    esac
    exec 3<>"/dev/tcp/127.0.0.1/$port"
    printf 'GET %s HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' "$path" >&3
    read -r protocol code rest <&3
    [[ "$code" == 200 ]]
    exit
fi

# Create credentials only on the first start. Never print secrets in service logs.
random_secret() {
    od -An -N24 -tx1 /dev/urandom | tr -d ' \n'
}
key=/shared/service.key
accounts=/state/demo-accounts.txt
case "$SERVICE" in
    Inventory.Service)
        if [[ ! -e "$key" ]]; then
            random_secret > "$key.tmp"
            mv "$key.tmp" "$key"
        fi
        ;;
    Orders.Service)
        if [[ ! -e "$accounts" ]]; then
            if [[ -e /state/orders.db ]]; then
                echo "Missing original demo-accounts.txt for the existing order database." >&2
                exit 1
            fi
            for user in admin warehouse sales; do
                printf '%s %s\n' "$user" "$(random_secret)"
            done > "$accounts.tmp"
            mv "$accounts.tmp" "$accounts"
        fi
        {
            read -r admin Auth__AdminPassword
            read -r warehouse Auth__WarehousePassword
            read -r sales Auth__SalesPassword
        } < "$accounts"
        [[ "$admin" == admin && "$warehouse" == warehouse && "$sales" == sales ]]
        export Auth__AdminPassword Auth__WarehousePassword Auth__SalesPassword
        ;;
    *) exit 1 ;;
esac
InternalServiceKey=$(cat "$key")
export InternalServiceKey
exec dotnet "$SERVICE.dll"
