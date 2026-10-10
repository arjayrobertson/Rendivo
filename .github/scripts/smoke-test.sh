#!/usr/bin/env bash
# End-to-end check of the Docker Compose stack: a guest books, the verification email arrives in Mailpit, and the
# Aspire dashboard is up to receive the API's telemetry. Run after `docker compose up --wait`.
set -euo pipefail

api=${API_URL:-http://localhost:8080}
mailpit=${MAILPIT_URL:-http://localhost:8025}
dashboard=${DASHBOARD_URL:-http://localhost:18888}
run=$(date +%s)
guest="guest-$run@example.com"

# POSTs or PUTs JSON and prints the response body; fails on an unexpected status.
send() {
  local method=$1 path=$2 body=$3 expected=$4 token=${5:-}
  local response status
  response=$(curl --silent --show-error --write-out '\n%{http_code}' --request "$method" "$api$path" \
    --header 'Content-Type: application/json' ${token:+--header "Authorization: Bearer $token"} --data "$body")
  status=${response##*$'\n'}
  if [ "$status" != "$expected" ]; then
    echo "$method $path returned $status, expected $expected: ${response%$'\n'*}" >&2
    exit 1
  fi
  printf '%s' "${response%$'\n'*}"
}

echo "Registering a business"
token=$(send POST /tenants "{\"businessName\":\"Smoke Clinic\",\"slug\":\"smoke-$run\",\"email\":\"owner-$run@example.com\",\"password\":\"correct horse battery\"}" 201 | jq -r .accessToken)

echo "Adding a service and a staff member who works 09:00-12:00 every day"
service=$(send POST /services '{"name":"Cleaning","durationMinutes":60,"bufferMinutes":15,"price":1200}' 201 "$token" | jq -r .id)
staff=$(send POST /staff '{"displayName":"Dr. Reyes"}' 201 "$token" | jq -r .id)
send PUT "/staff/$staff/services" "{\"serviceIds\":[\"$service\"]}" 200 "$token" > /dev/null
ranges=$(printf '{"dayOfWeek":"%s","start":"09:00","end":"12:00"},' Sunday Monday Tuesday Wednesday Thursday Friday Saturday)
ranges="[${ranges%,}]"
send PUT "/staff/$staff/working-hours" "{\"ranges\":$ranges}" 200 "$token" > /dev/null

# 09:00 in Manila, the default time zone, ten days from now: 01:00 UTC.
start="$(date -u -d '+10 days' +%Y-%m-%d)T01:00:00Z"
echo "Booking as $guest at $start"
send POST "/t/smoke-$run/appointments" "{\"serviceId\":\"$service\",\"staffMemberId\":\"$staff\",\"startUtc\":\"$start\",\"guest\":{\"name\":\"Maria Santos\",\"email\":\"$guest\",\"phone\":\"+63 917 555 0199\"}}" 201 > /dev/null

echo "Waiting for the verification email in Mailpit"
for _ in $(seq 1 30); do
  count=$(curl --silent --fail "$mailpit/api/v1/search?query=to:$guest" | jq -r '(.messages // []) | length' || echo 0)
  if [ "${count:-0}" -ge 1 ]; then
    echo "The email arrived"
    break
  fi
  sleep 2
done
[ "${count:-0}" -ge 1 ] || { echo "No email reached Mailpit for $guest" >&2; exit 1; }

echo "Checking the Aspire dashboard"
curl --fail --silent --show-error --location --output /dev/null "$dashboard"
echo "Smoke test passed"
