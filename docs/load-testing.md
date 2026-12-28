# Load testing

`loadtest/booking.js` is a [k6](https://grafana.com/docs/k6/latest/) script. Each virtual user
does what a customer looking for a time does, over and over: reads the business, the open days of a
service and the free times on one day. Those reads are the hot path; bookings are rare next to them. It fails when:

- more than 1% of requests fail,
- the 95th percentile response time is over 500 ms, or
- more than 1% of checks (expected status codes) fail.

CI runs it against the production container on every push (`container` job, 10 users for 20
seconds), so a change that makes the API much slower or breaks it under load fails the build.

## Run it

Start the API the way production runs it, with rate limiting off (otherwise the limit is what gets
measured: one client from one IP hits it in seconds):

```bash
echo "RATE_LIMITING_ENABLED=false" >> .env
docker compose up -d --build
docker run --rm -i --network host grafana/k6:2.4.0 run - < loadtest/booking.js
```

Change the load with `-e`: `docker run --rm -i --network host -e VUS=50 -e DURATION=2m grafana/k6:2.4.0 run - < loadtest/booking.js`.
With k6 installed, `k6 run -e VUS=50 loadtest/booking.js` does the same.

The endpoints are public, so no token is needed. On a fresh database there are no services yet,
so the script measures only `GET /v1/public/business`, which is what CI does. Add services and a
team member first (the owner pages) to measure the free-time search.

Put rate limiting back on (`RATE_LIMITING_ENABLED=true`, or remove the line) when you are done.

## A measured number

Not measured for this example yet. Ekin's template measured about 877 requests a second (p95
40.6 ms) for its notes example on a 4 vCPU machine with PostgreSQL; this app uses SQLite and a
heavier read (free times are computed per request), so measure before you rely on a number.

## Reading the result

- `http_req_duration` p(95): the response time 95% of requests beat. Watch this more than the average.
- `http_req_failed`: share of requests that failed (status 400 and above, or no answer).
- `http_reqs`: total requests and the rate per second.
- `checks`: share of status checks that passed.

With the `monitoring` profile up, watch the API overview dashboard while the test runs: response
time by route, the thread pool queue and GC show where the time goes.

## Tips

- Run k6 on a different machine from the API for numbers that matter: on the same machine they
  compete for CPU.
- Ramp up instead of jumping: replace the scenario with a `ramping-vus` executor to find the point
  where the p95 starts to climb.
- Never point a load test at a server you do not own, or at production without warning the team.
