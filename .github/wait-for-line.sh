#!/bin/sh
# Waits until a line from an app can be found on the search page: wait-for-line.sh <source> <text>
set -eu

for _ in $(seq 60); do
    if curl --silent --get localhost:5165 --data-urlencode "source=$1" --data-urlencode "text=$2" \
        | grep -qF "<span>$2"; then
        echo "Found '$2' from $1"
        exit 0
    fi
    sleep 1
done

echo "Can't find '$2' from $1" >&2
exit 1
