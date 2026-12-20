// Standalone stub of the carrier and ПРРО APIs for MANUAL Stage 28 E2E runs.
// Mirrors ERP.IntegrationTests/DeliveryApiStubServer.cs and
// FiscalApiStubServer.cs (same envelopes), but with fixed ports and a control
// plane so a scenario can flip statuses/rejections while the API is running.
//
//   node scripts/e2e-stub-server.mjs
//
//   9901  Nova Poshta stub      -> Delivery:NovaPoshta:BaseUrl=http://127.0.0.1:9901/
//   9902  Ukrposhta stub        -> Delivery:Ukrposhta:BaseUrl=http://127.0.0.1:9902/
//   9903  Checkbox ПРРО stub    -> Fiscal:Checkbox:BaseUrl=http://127.0.0.1:9903/
//   9900  control plane         -> GET  /__state
//                                  POST /__control {npStatusText, ukStatusText,
//                                         rejectCreates, rejectStatusPolls, rejectIssues}
//
// Dev-only tool: never point real provider keys at it, never expose it publicly.

import http from 'node:http';

const state = {
  npCounter: 0,
  ukCounter: 0,
  rcptCounter: 0,
  npStatusText: 'accepted',
  ukStatusText: 'accept',
  rejectCreates: false,
  rejectStatusPolls: false,
  rejectIssues: false,
};

const log = (line) => console.log(`[stub] ${new Date().toISOString()} ${line}`);

function readBody(req) {
  return new Promise((resolve) => {
    const chunks = [];
    req.on('data', (c) => chunks.push(c));
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
  });
}

function send(res, obj) {
  const body = Buffer.from(JSON.stringify(obj), 'utf8');
  res.writeHead(200, { 'Content-Type': 'application/json', 'Content-Length': body.length });
  res.end(body);
}

// --- Nova Poshta (9901): envelope { apiKey, modelName, calledMethod, ... } ---
const npServer = http.createServer(async (req, res) => {
  const body = await readBody(req);
  let calledMethod = null;
  let malformed = false;
  try {
    calledMethod = JSON.parse(body).calledMethod ?? null;
  } catch {
    malformed = true; // mirror DeliveryApiStubServer: bad JSON != unknown method
  }

  let json;
  if (calledMethod === 'create') {
    json = state.rejectCreates
      ? { success: false, errors: ['Невірний API-ключ.'] }
      : {
          success: true,
          data: [
            {
              Ref: `NP-REF-${String(++state.npCounter).padStart(6, '0')}`,
              IntDocNumber: `NP-${String(state.npCounter).padStart(6, '0')}`,
            },
          ],
        };
  } else if (calledMethod === 'getStatusDocuments') {
    json = state.rejectStatusPolls
      ? { success: false, errors: ['Сервіс статусів тимчасово недоступний.'] }
      : {
          success: true,
          data: [
            {
              StateName: state.npStatusText,
              DateTime: new Date().toISOString().slice(0, 19).replace('T', ' '),
              EventLocation: 'м. Львів',
              ShortAddress: 'вул. Городоцька, 243',
            },
          ],
        };
  } else if (malformed) {
    json = { success: false, errors: ['Некоректний запит.'] };
  } else {
    json = { success: false, errors: ['Невідомий метод.'] };
  }

  log(`NP  ${calledMethod ?? '(no calledMethod)'} -> success:${json.success}`);
  send(res, json);
});

// --- Ukrposhta (9902): POST .../status for polls, anything else creates ---
const ukServer = http.createServer(async (req, res) => {
  await readBody(req); // drain; the contract is unconfirmed, payload unused
  const path = (req.url ?? '').split('?')[0];
  const isStatus = path.toLowerCase().endsWith('/status');

  let json;
  if (isStatus) {
    json = state.rejectStatusPolls
      ? { success: false, errors: ['Сервіс статусів тимчасово недоступний.'] }
      : {
          success: true,
          data: {
            status: state.ukStatusText,
            statusDescription: 'Статус із заглушки',
            city: 'м. Київ',
            warehouse: 'відділення 01005',
            occurredAt: new Date().toISOString(),
          },
        };
  } else {
    json = state.rejectCreates
      ? { success: false, errors: ['Невірний API-ключ.'] }
      : {
          success: true,
          data: {
            id: `UK-${String(++state.ukCounter).padStart(6, '0')}`,
            trackingNumber: `UK-${String(state.ukCounter).padStart(6, '0')}`,
          },
        };
  }

  log(`UP  ${isStatus ? 'status' : 'create'} -> success:${json.success}`);
  send(res, json);
});

// --- Checkbox ПРРО (9903): single endpoint, any POST issues a receipt ---
const fiscalServer = http.createServer(async (req, res) => {
  await readBody(req); // drain; the contract is unconfirmed, payload unused
  const json = state.rejectIssues
    ? { success: false, errors: ['Невірний API-ключ.'] }
    : {
        success: true,
        data: {
          receiptNumber: `RCPT-${String(++state.rcptCounter).padStart(6, '0')}`,
          fiscalSign: `SIGN-${String(state.rcptCounter).padStart(6, '0')}`,
        },
      };
  log(`PRR ${req.method} ${req.url} -> success:${json.success}`);
  send(res, json);
});

// --- Control plane (9900) ---
const controlServer = http.createServer(async (req, res) => {
  if (req.method === 'GET' && req.url === '/__state') {
    send(res, state);
    return;
  }
  if (req.method === 'POST' && req.url === '/__control') {
    const body = await readBody(req);
    try {
      const patch = JSON.parse(body);
      for (const key of Object.keys(state)) {
        if (key in patch) state[key] = patch[key];
      }
      log(`control -> ${JSON.stringify(patch)}`);
      send(res, state);
    } catch {
      res.writeHead(400, { 'Content-Type': 'application/json' });
      res.end('{"error":"invalid JSON"}');
    }
    return;
  }
  res.writeHead(404);
  res.end();
});

function listen(server, port, message) {
  server.on('error', (err) => {
    console.error(`[stub] port ${port} is already in use (${err.code}); ` +
      'another stub instance is likely still running.');
    process.exit(1);
  });
  server.listen(port, '127.0.0.1', () => log(message));
}

listen(npServer, 9901, 'Nova Poshta stub on http://127.0.0.1:9901/');
listen(ukServer, 9902, 'Ukrposhta stub on http://127.0.0.1:9902/');
listen(fiscalServer, 9903, 'Checkbox ПРРО stub on http://127.0.0.1:9903/');
listen(controlServer, 9900, 'control on http://127.0.0.1:9900/__state');
