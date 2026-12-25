#!/usr/bin/env node
/*
 * Mobile E2E runner (Maestro on the Android emulator, app in Expo Go).
 *
 * For each flow it creates fresh test data in the LOCAL fleetsync_dev database (a trip for driver@ today on an
 * E2E vehicle, and its chat room), runs the flow, then deletes the data again, pass or fail. It also pauses any
 * trip driver@ already has in progress (Home always shows that one first) and puts it back afterwards.
 *
 * Needs: Postgres from compose.yaml, the API on :5215 against fleetsync_dev (Drafts:Enabled=true), an emulator
 * with Expo Go, Maestro on PATH, and E2E_PASSWORD (the dev test accounts password). Starts Metro itself.
 * Usage: npm run test:e2e [-- flow-name ...]
 */
import { execFileSync, spawn } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

const here = import.meta.dirname;
const repoRoot = path.resolve(here, '../../..');
const apiUrl = process.env.E2E_API_URL ?? 'http://localhost:5215';
const metroPort = 8081;
const pausedFile = path.join(here, '.paused-trips.json');
const galleryPhoto = path.resolve(here, '../assets/images/icon.png');
const START_KM = 100_000;

const password = process.env.E2E_PASSWORD;
if (!password) fail('Set E2E_PASSWORD to the dev test accounts password (Auth:DevTestAccounts:Password in user-secrets).');

function fail(message) {
  console.error(`\n✘ ${message}`);
  process.exit(1);
}

// ---- Local database ----------------------------------------------------------
// psql runs inside the compose `postgres` container, so this can only ever reach the local database.

function sql(statement) {
  return execFileSync(
    'docker',
    ['compose', 'exec', '-T', 'postgres', 'psql', '-U', 'fleetsync', '-d', 'fleetsync_dev', '-v', 'ON_ERROR_STOP=1', '-Atc', statement],
    { cwd: repoRoot, encoding: 'utf8' },
  ).trim();
}

const userId = (role) => {
  const id = sql(`select "Id" from identity."Users" where "Email" = '${role}@fleetsync.local'`);
  if (!id) fail(`No ${role}@fleetsync.local in fleetsync_dev: start the API once in Development so it seeds the test accounts.`);
  return id;
};

const ids = { driver: userId('driver'), mechanic: userId('mechanic'), coordinator: userId('coordinator'), customer: userId('customer') };

/** A vehicle of our own with a known odometer, so the flows can type fixed readings. */
function createVehicle() {
  const vehicle = { id: randomUUID(), plate: `E2E-${randomUUID().slice(0, 6).toUpperCase()}` };
  sql(`create temp table v as select * from fleet."Vehicles" order by "CreatedAt" limit 1;
       update v set "Id" = '${vehicle.id}', "Plate" = '${vehicle.plate}', "CurrentOdometerKm" = ${START_KM}, "CreatedAt" = now();
       insert into fleet."Vehicles" select * from v;`);
  return vehicle;
}

function deleteVehicle(vehicle) {
  sql(`delete from fleet."OdometerReadings" where "VehicleId" = '${vehicle.id}';
       delete from fleet."Vehicles" where "Id" = '${vehicle.id}';`);
}

/** Raises the vehicle's reading behind the app's back (the server now knows a higher one than the screen shows). */
function setOdometer(vehicle, km) {
  sql(`update fleet."Vehicles" set "CurrentOdometerKm" = ${km} where "Id" = '${vehicle.id}'`);
}

/**
 * An Assigned trip for driver@ at 00:01 today (Sri Lanka), so it is the earliest one Home shows, and its order,
 * which gives it a chat room. The trip is cloned from a seeded sample trip; the ORD-SAMPLE- prefix tells Trips not to
 * move the order along with the trip.
 */
function createTrip(vehicle) {
  const suffix = randomUUID().slice(0, 6).toUpperCase();
  const trip = { id: randomUUID(), orderId: randomUUID(), number: `TRP-E2E-${suffix}`, orderNumber: `ORD-SAMPLE-E2E${suffix}`, city: `E2E ${suffix}` };
  const dayStart = `(date_trunc('day', now() at time zone 'Asia/Colombo') at time zone 'Asia/Colombo')`;
  sql(`create temp table t as select * from trips."Trips" where "OrderNumber" like 'ORD-SAMPLE-%' order by "CreatedAt" limit 1;
       update t set "Id" = '${trip.id}', "TripNumber" = '${trip.number}', "OrderId" = '${trip.orderId}', "OrderNumber" = '${trip.orderNumber}',
         "CustomerName" = 'E2E Test Co', "Destination_City" = '${trip.city}', "Status" = 'Assigned',
         "PlannedStart" = ${dayStart} + interval '1 minute', "PlannedEnd" = ${dayStart} + interval '3 hours',
         "VehicleId" = '${vehicle.id}', "DriverUserId" = '${ids.driver}', "MechanicUserId" = '${ids.mechanic}',
         "CreatedAt" = now(), "UpdatedAt" = now(), "StartedAt" = null, "StartOdometerKm" = null, "CargoPickedUpAt" = null,
         "PickupHandedOverBy" = null, "PickupCargoCondition" = null, "PickupSealNumber" = null, "DeliveredAt" = null,
         "CompletedAt" = null, "EndOdometerKm" = null, "CancelledAt" = null, "CancelledByUserId" = null, "CancellationReason" = null;
       insert into trips."Trips" select * from t;
       insert into trips."TripAssignments" ("Id", "TripId", "VehicleId", "DriverUserId", "MechanicUserId", "AssignedByUserId", "AssignedAt")
         values ('${randomUUID()}', '${trip.id}', '${vehicle.id}', '${ids.driver}', '${ids.mechanic}', '${ids.coordinator}', now());
       insert into orders."TransportOrders" ("Id", "OrderNumber", "CustomerUserId", "Customer_CompanyName", "Customer_ContactName",
         "Customer_ContactEmail", "Pickup_Address", "Pickup_City", "Destination_Address", "Destination_City", "PickupAt",
         "Cargo_Type", "Cargo_Description", "Cargo_WeightKg", "Cargo_UnitsCount", "Status", "PaymentStatus",
         "ReviewedByUserId", "TripId", "TripNumber", "CreatedAt", "UpdatedAt")
         select "OrderId", "OrderNumber", '${ids.customer}', "CustomerName", 'E2E Customer', 'customer@fleetsync.local',
         "Pickup_Address", "Pickup_City", "Destination_Address", "Destination_City", "PlannedStart",
         'Cartons', "Cargo_Description", "Cargo_WeightKg", "Cargo_UnitsCount", 'TripScheduled', 'Paid',
         '${ids.coordinator}', "Id", "TripNumber", now(), now() from t;`);
  return trip;
}

function deleteTrip(trip) {
  sql(`delete from trips."ProofOfDeliveryPhotos" where "ProofOfDeliveryId" in (select "Id" from trips."ProofsOfDelivery" where "TripId" = '${trip.id}');
       delete from trips."ProofsOfDelivery" where "TripId" = '${trip.id}';
       delete from trips."TripPickupPhotos" where "TripId" = '${trip.id}';
       delete from trips."TripNotes" where "TripId" = '${trip.id}';
       delete from trips."TripEvents" where "TripId" = '${trip.id}';
       delete from trips."TripAssignments" where "TripId" = '${trip.id}';
       delete from trips."Trips" where "Id" = '${trip.id}';
       delete from chat."ChatMessages" where "ConversationId" in (select "Id" from chat."ChatConversations" where "OrderId" = '${trip.orderId}');
       delete from chat."ChatConversations" where "OrderId" = '${trip.orderId}';
       delete from orders."TransportOrders" where "Id" = '${trip.orderId}';
       delete from notifications."Notifications" where "Data"->>'tripNumber' = '${trip.number}' or "Data"->>'orderNumber' = '${trip.orderNumber}';`);
}

// ---- Pausing driver@'s own trip in progress ------------------------------------------------

/** Puts back trips a previous run paused (also after a crash, since the backup file is still there). */
function restorePausedTrips() {
  if (!fs.existsSync(pausedFile)) return;
  for (const t of JSON.parse(fs.readFileSync(pausedFile, 'utf8'))) {
    sql(`update trips."Trips" set "Status" = '${t.status}', "PlannedStart" = '${t.plannedStart}', "PlannedEnd" = '${t.plannedEnd}' where "Id" = '${t.id}'`);
    console.log(`  restored ${t.number} (${t.status})`);
  }
  fs.rmSync(pausedFile);
}

/** Moves driver@'s trips in progress out of Home's way: Assigned, 30 days later. The backup is written first. */
function pauseTripsInProgress() {
  const rows = sql(`select coalesce(json_agg(json_build_object('id', "Id", 'number', "TripNumber", 'status', "Status",
      'plannedStart', "PlannedStart", 'plannedEnd', "PlannedEnd")), '[]') from trips."Trips"
    where "DriverUserId" = '${ids.driver}' and "Status" = 'InProgress' and "TripNumber" not like 'TRP-E2E-%'`);
  const trips = JSON.parse(rows);
  if (trips.length === 0) return;
  fs.writeFileSync(pausedFile, JSON.stringify(trips, null, 2));
  for (const t of trips) {
    sql(`update trips."Trips" set "Status" = 'Assigned', "PlannedStart" = "PlannedStart" + interval '30 days',
         "PlannedEnd" = "PlannedEnd" + interval '30 days' where "Id" = '${t.id}'`);
    console.log(`  paused ${t.number} for this run`);
  }
}

// ---- API -------------------------------------------------------------------------

async function api(method, route, { token, json, form } = {}) {
  const send = () => fetch(`${apiUrl}/api${route}`, {
    method,
    headers: { ...(token && { authorization: `Bearer ${token}` }), ...(json && { 'content-type': 'application/json' }) },
    body: json ? JSON.stringify(json) : form,
  });
  // A keep-alive connection the API closed while a flow ran fails once; the trip steps are safe to repeat.
  const response = await send().catch(send);
  if (!response.ok) throw new Error(`${method} ${route} → ${response.status} ${await response.text()}`);
  return response.status === 204 ? null : response.json();
}

const token = async (role) =>
  (await api('POST', '/auth/login', { json: { email: `${role}@fleetsync.local`, password } })).accessToken;

/**
 * Stops the run unless the API reads the local database. It looks up a password-reset token written only
 * to local fleetsync_dev: anonymous and read-only, so nothing is signed in or written if the API points elsewhere.
 */
async function checkApiUsesLocalDatabase() {
  const raw = randomUUID();
  const id = randomUUID();
  sql(`insert into identity."OneTimeTokens" ("Id", "UserId", "Purpose", "TokenHash", "CreatedAt", "ExpiresAt")
       values ('${id}', '${ids.customer}', 'PasswordReset', '${createHash('sha256').update(raw).digest('hex')}', now(), now() + interval '2 minutes');`);
  const problem = await api('POST', '/auth/reset-password/lookup', { json: { token: raw } }).then(() => null, (error) => error.message);
  sql(`delete from identity."OneTimeTokens" where "Id" = '${id}';`);
  if (problem) fail(`The API at ${apiUrl} can't see the local fleetsync_dev data (${problem}). Start it against the local database.`);
}

// ---- Device and Metro ------------------------------------------------------------------

function adb(...args) {
  return execFileSync('adb', args, { encoding: 'utf8' }).trim();
}

function checkDevice() {
  try {
    if (!adb('devices').split('\n').slice(1).some((line) => line.endsWith('\tdevice'))) fail('No emulator: start one (emulator -avd fleetsync).');
  } catch {
    fail('adb not found: add the Android SDK platform-tools to PATH.');
  }
  if (!adb('shell', 'pm', 'list', 'packages', 'host.exp.exponent')) {
    fail('Expo Go is not on the emulator: run `npx expo start --android` once in apps/mobile, then try again.');
  }
  // A photo in the emulator's gallery for the pickup step.
  adb('push', galleryPhoto, '/sdcard/Pictures/e2e-cargo.png');
  adb('shell', 'content', 'call', '--method', 'scan_volume', '--uri', 'content://media', '--arg', 'external_primary');
}

async function startMetro() {
  // The emulator reaches the computer's localhost as 10.0.2.2. --no-dev bakes this value in at build time;
  // a dev bundle would let .env.local override it while the app runs.
  const metro = spawn('npx', ['expo', 'start', '--clear', '--no-dev', '--port', String(metroPort)], {
    cwd: path.resolve(here, '..'),
    env: { ...process.env, EXPO_PUBLIC_API_BASE_URL: `http://10.0.2.2:${new URL(apiUrl).port}/api`, CI: '1' },
    stdio: 'ignore',
    detached: true,
  });
  for (let i = 0; i < 120; i++) {
    const status = await fetch(`http://localhost:${metroPort}/status`).then((r) => r.text()).catch(() => '');
    if (status.includes('running')) return metro;
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  process.kill(-metro.pid);
  fail(`Metro did not start on :${metroPort} (is another dev server using it?).`);
}

function maestro(flow, env) {
  const vars = Object.fromEntries(Object.entries(env).map(([key, value]) => [`MAESTRO_${key}`, String(value)]));
  try {
    // Variables go in the environment (MAESTRO_*), so the password never shows in the process list.
    execFileSync('maestro', ['test', path.join(here, 'flows', `${flow}.yaml`)], { stdio: 'inherit', env: { ...process.env, ...vars } });
    return true;
  } catch {
    return false;
  }
}

// ---- Flows -------------------------------------------------------------------------

/** Each flow: what it needs set up, and how to run it (some run Maestro in two parts around a data change). */
const flows = {
  'driver-happy-path': async ({ trip }) => maestro('driver-happy-path', { TRIP: trip.number, CITY: trip.city }),
  'wrong-password': async () => maestro('wrong-password', {}),
  'odometer-below-last': async ({ trip, vehicle }) =>
    maestro('odometer-below-last-open', { TRIP: trip.number }) &&
    (setOdometer(vehicle, START_KM + 500), maestro('odometer-below-last-submit', {})),
  'complete-before-pod': async ({ trip }) => {
    const driver = await token('driver');
    await api('POST', `/trips/${trip.number}/start`, { token: driver, json: { startOdometerKm: START_KM + 50, startedAt: new Date().toISOString() } });
    const form = new FormData();
    form.append('handedOverBy', 'E2E Warehouse');
    form.append('cargoCondition', 'all-loaded');
    await api('POST', `/trips/${trip.number}/pickup`, { token: driver, form });
    return maestro('complete-before-pod', { TRIP: trip.number });
  },
  'chat-offline-retry': async ({ trip }) => maestro('chat-offline-retry', { TRIP: trip.number }),
  'notification-switch-revert': async () => {
    await api('PUT', '/notifications/preferences', { token: await token('driver'), json: { tripUpdates: true, chatMessages: true } });
    return maestro('notification-switch-revert', {});
  },
};

const chosen = process.argv.slice(2).length ? process.argv.slice(2) : Object.keys(flows);
const unknown = chosen.filter((name) => !flows[name]);
if (unknown.length) fail(`Unknown flow: ${unknown.join(', ')}. Flows: ${Object.keys(flows).join(', ')}`);

process.env.MAESTRO_E2E_PASSWORD = password;
checkDevice();
restorePausedTrips();

await checkApiUsesLocalDatabase();
const vehicle = createVehicle();
let metro;
const results = [];
try {
  pauseTripsInProgress();
  metro = await startMetro();

  for (const name of chosen) {
    console.log(`\n▶ ${name}`);
    const trip = createTrip(vehicle);
    setOdometer(vehicle, START_KM);
    try {
      results.push([name, await flows[name]({ trip, vehicle })]);
    } catch (error) {
      console.error(error);
      results.push([name, false]);
    } finally {
      deleteTrip(trip);
    }
  }
} finally {
  if (metro) process.kill(-metro.pid);
  deleteVehicle(vehicle);
  restorePausedTrips();
}

console.log('\nResults');
for (const [name, passed] of results) console.log(`  ${passed ? '✓' : '✘'} ${name}`);
process.exit(results.every(([, passed]) => passed) ? 0 : 1);
