// k6 load test: many people opening the Mini App at once.
// Opening the app fires the same batch of reads the client sends on start; each virtual user
// does that, waits a little as a person would, and does it again.
//
//   API: Demo__Enabled=true and the rate limit raised (RateLimiting__TokenLimit, __TokensPerMinute),
//        since every virtual user is the same demo visitor from one address.
//   docker run --rm --network host -v "$PWD/benchmarks/load:/scripts" grafana/k6 run /scripts/open-app.js -e API=http://localhost:8080
import http from 'k6/http';
import { check, sleep } from 'k6';

const API = __ENV.API || 'http://localhost:8080';
const headers = { Authorization: 'demo en' };

// -e MODE=stress: no pauses, 50 users — how many requests a second the API serves at most.
const stress = __ENV.MODE === 'stress';

export const options = {
  scenarios: stress ? {
    stress: { executor: 'constant-vus', vus: 50, duration: '45s' },
  } : {
    open_app: {
      executor: 'ramping-vus',
      stages: [
        { duration: '20s', target: 25 },
        { duration: '60s', target: 25 },
        { duration: '10s', target: 0 },
      ],
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<500'],
  },
};

const startup = [
  '/api/v1/profile',
  '/api/v1/categories',
  '/api/v1/transactions?pageSize=20&currency=AMD',
  '/api/v1/transactions/summary?mode=month&currency=AMD',
  '/api/v1/recurring',
  '/api/v1/budgets',
  '/api/v1/goals',
  '/api/v1/reserves',
  '/api/v1/tags',
  '/api/v1/exchange/rates',
  '/api/v1/wallets',
  '/api/v1/accounts?currency=AMD',
  '/api/v1/transfers',
  '/api/v1/capital?currency=AMD',
  '/api/v1/profile/onboarding',
];

export default function () {
  const responses = http.batch(startup.map((path) => ['GET', `${API}${path}`, null, { headers, tags: { name: path.split('?')[0] } }]));
  check(responses, { 'all 200': (r) => r.every((x) => x.status === 200) });

  // Then a look at the reports tab, as many do.
  const reports = http.get(`${API}/api/v1/reports?months=12`, { headers, tags: { name: '/api/v1/reports' } });
  check(reports, { 'reports 200': (r) => r.status === 200 });

  if (!stress) sleep(1 + Math.random() * 2);
}
