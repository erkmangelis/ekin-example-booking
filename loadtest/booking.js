// k6 load test for the customer side of booking: https://grafana.com/docs/k6/latest/
//   k6 run loadtest/booking.js
//   docker run --rm -i --network host grafana/k6:2.4.0 run - < loadtest/booking.js
// Each virtual user does what a customer looking for a time does: reads the business, the open days
// of a service and the free times on one of them. Those reads are the hot path; bookings are few.
// Settings come from environment variables (k6 run -e NAME=value, or docker run -e NAME=value):
//   BASE_URL   the API, http://localhost:8080 by default
//   VUS        concurrent virtual users, 20 by default
//   DURATION   how long to keep the load up, 30s by default
// With no services set up (a fresh database), only the business endpoint is measured.
// Turn rate limiting off for the API under test (RATE_LIMITING_ENABLED=false in compose), or the
// limit, not the API, is what gets measured. See docs/load-testing.md.
import http from 'k6/http';
import { check, group } from 'k6';

const baseUrl = __ENV.BASE_URL || 'http://localhost:8080';

export const options = {
  scenarios: {
    customers: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 20),
      duration: __ENV.DURATION || '30s',
    },
  },
  // The run fails when these are not met, so CI fails on a regression.
  thresholds: {
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<500'],
    checks: ['rate>0.99'],
  },
};

const isoDay = (date) => date.toISOString().slice(0, 10);

export function setup() {
  const ready = http.get(`${baseUrl}/health/ready`);
  if (ready.status !== 200) {
    throw new Error(`${baseUrl}/health/ready answered ${ready.status}; start the API first.`);
  }
  const business = http.get(`${baseUrl}/v1/public/business`);
  const services = business.status === 200 ? business.json('services') : [];
  if (services.length === 0) {
    console.warn('No services: measuring the business endpoint only.');
  }
  return { serviceIds: services.map((s) => s.id) };
}

export default function (data) {
  group('find a free time', () => {
    const business = http.get(`${baseUrl}/v1/public/business`, { tags: { name: 'GET /v1/public/business' } });
    check(business, { 'business answers 200': (r) => r.status === 200 });
    if (data.serviceIds.length === 0) {
      return;
    }

    const serviceId = data.serviceIds[(__VU + __ITER) % data.serviceIds.length];
    const from = new Date();
    const to = new Date(from.getTime() + 27 * 86400000);
    const days = http.get(`${baseUrl}/v1/public/open-days?serviceId=${serviceId}&from=${isoDay(from)}&to=${isoDay(to)}`, { tags: { name: 'GET /v1/public/open-days' } });
    check(days, { 'open days answer 200': (r) => r.status === 200 });
    const open = days.status === 200 ? days.json('days') : [];
    if (open.length === 0) {
      return;
    }

    const day = open[__ITER % open.length];
    const slots = http.get(`${baseUrl}/v1/public/slots?serviceId=${serviceId}&day=${day}`, { tags: { name: 'GET /v1/public/slots' } });
    check(slots, { 'slots answer 200': (r) => r.status === 200 });
  });
}
