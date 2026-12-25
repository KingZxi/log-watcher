#!/bin/sh
# Checks that every chart on the Grafana dashboard has something to show. A new version of a package can
# rename its numbers, and then a chart would just stay empty.
set -eu

ask() {
    curl --silent --fail --get "localhost:3000/api/datasources/proxy/uid/$1" --data-urlencode "$2"
}

# Tries for a minute, because the numbers are sent every 10 seconds
wait_for() {
    for _ in $(seq 60); do
        # Gives "Time to search" something to measure
        curl --silent --output /dev/null localhost:5165
        if ask "$1" "$2" | jq --exit-status "$3" > /dev/null; then
            echo "OK: $2"
            return
        fi
        sleep 1
    done
    echo "Nothing to show for: $2" >&2
    exit 1
}

queries=$(jq --raw-output '.panels[].targets[].expr // empty' docker/grafana/log-watcher.json)
echo "$queries" | sed 's/\$__rate_interval/5m/g' | while read -r query; do
    wait_for prometheus/api/v1/query "query=$query" '.data.result | any(.value[1] != "NaN")'
done

wait_for tempo/api/search 'q={ kind = server && name = "POST /api/ingest" } >> { name = "save logs" }' '.traces | length > 0'
