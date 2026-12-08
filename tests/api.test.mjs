import { test, before, after } from "node:test";
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdtempSync, rmSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { DatabaseSync } from "node:sqlite";
const dir = mkdtempSync(path.join(tmpdir(), "remote-link-")),
  secret = "a".repeat(48);
let child, base, a, b, device;
before(async () => {
  child = spawn(process.execPath, ["server/server.mjs"], {
    env: {
      ...process.env,
      DATA_DIR: dir,
      PORT: "0",
      DOWNLOAD_DIR: dir,
      MASTER_KEY: "ab".repeat(32),
    },
    stdio: ["ignore", "pipe", "pipe"],
  });
  const [chunk] = await once(child.stdout, "data");
  base = "http://127.0.0.1:" + String(chunk).trim().split(" ").at(-1);
});
after(async () => {
  child.kill();
  if (child.exitCode === null) await once(child, "exit");
  rmSync(dir, { recursive: true, force: true });
});
async function call(route, data, token) {
  const r = await fetch(base + route, {
    method: data === undefined ? "GET" : "POST",
    headers: {
      ...(data === undefined ? {} : { "Content-Type": "application/json" }),
      ...(token ? { Authorization: "Bearer " + token } : {}),
    },
    body: data === undefined ? undefined : JSON.stringify(data),
  });
  return { status: r.status, body: await r.json() };
}
test("registration/login validate credentials and issue distinct opaque sessions", async () => {
  assert.equal(
    (await call("/api/register", { username: "ab", password: "short" })).status,
    400,
  );
  a = (
    await call("/api/register", {
      username: "tester-one",
      password: "test-password-123",
    })
  ).body;
  b = (
    await call("/api/register", {
      username: "tester-two",
      password: "other-password-123",
    })
  ).body;
  assert.equal(a.token.length, 64);
  assert.notEqual(a.user.id, b.user.id);
  assert.equal(
    (
      await call("/api/register", {
        username: "TESTER-ONE",
        password: "test-password-123",
      })
    ).status,
    409,
  );
  assert.equal(
    (
      await call("/api/login", {
        username: "tester-one",
        password: "bad-password-123",
      })
    ).status,
    401,
  );
  assert.equal(
    (
      await call("/api/login", {
        username: "tester-one",
        password: "test-password-123",
      })
    ).status,
    200,
  );
  assert.equal((await call("/api/devices")).status, 401);
});
test("device bind requires a strong unique credential and preserves account isolation", async () => {
  assert.equal(
    (
      await call(
        "/api/devices/register",
        {
          name: "host",
          peerId: "123456789",
          password: "short",
          permissions: { remote: true, files: true, terminal: true },
        },
        a.token,
      )
    ).status,
    400,
  );
  const result = await call(
    "/api/devices/register",
    {
      name: "Test PC",
      peerId: "123456789",
      password: secret,
      permissions: { remote: true, files: true, terminal: false },
    },
    a.token,
  );
  assert.equal(result.status, 201);
  device = result.body;
  assert.equal(
    (await call("/api/devices", undefined, a.token)).body.devices.length,
    1,
  );
  assert.equal(
    (await call("/api/devices", undefined, b.token)).body.devices.length,
    0,
  );
  for (const action of ["connect", "rename", "remove", "heartbeat"])
    assert.equal(
      (
        await call(
          "/api/devices/" + device.id + "/" + action,
          {
            mode: "remote",
            name: "stolen",
            deviceToken: device.deviceToken,
            available: true,
          },
          b.token,
        )
      ).status,
      404,
    );
  assert.equal(
    (
      await call(
        "/api/devices/register",
        {
          name: "collision",
          peerId: "123456789",
          password: secret,
          permissions: { remote: true, files: true, terminal: true },
        },
        b.token,
      )
    ).status,
    409,
  );
});
test("online status requires owner device token and connect enforces per-device permissions", async () => {
  const route = "/api/devices/" + device.id;
  assert.equal(
    (await call(route + "/connect", { mode: "remote" }, a.token)).status,
    409,
  );
  assert.equal(
    (
      await call(
        route + "/heartbeat",
        { available: true, deviceToken: "wrong" },
        a.token,
      )
    ).status,
    403,
  );
  assert.equal(
    (
      await call(
        route + "/heartbeat",
        { available: true, deviceToken: device.deviceToken },
        a.token,
      )
    ).status,
    200,
  );
  const own = (await call("/api/devices", undefined, a.token)).body.devices[0];
  assert.equal(own.online, true);
  assert.equal(own.password, undefined);
  assert.equal(own.deviceToken, undefined);
  const connect = await call(route + "/connect", { mode: "remote" }, a.token);
  assert.equal(connect.status, 200);
  assert.equal(connect.body.password, secret);
  assert.equal(connect.body.transport, "direct-only");
  assert.equal(
    (await call(route + "/connect", { mode: "terminal" }, a.token)).status,
    403,
  );
  assert.equal(
    (await call(route + "/connect", { mode: "files" }, a.token)).status,
    200,
  );
  const db = new DatabaseSync(path.join(dir, "remote-link.sqlite"));
  const stored = db.prepare("SELECT secret FROM devices").get().secret;
  assert.notEqual(stored, secret);
  assert.equal(
    Buffer.from(stored, "base64").includes(Buffer.from(secret)),
    false,
  );
  db.close();
});
test("permissions can only be changed by the actual device; pause, rename and revoke work", async () => {
  const route = "/api/devices/" + device.id;
  assert.equal(
    (
      await call(
        route + "/permissions",
        {
          deviceToken: "bad",
          permissions: { remote: true, files: true, terminal: true },
        },
        a.token,
      )
    ).status,
    403,
  );
  assert.equal(
    (
      await call(
        route + "/permissions",
        {
          deviceToken: device.deviceToken,
          permissions: { remote: true, files: false, terminal: true },
        },
        a.token,
      )
    ).status,
    200,
  );
  assert.equal(
    (await call(route + "/connect", { mode: "files" }, a.token)).status,
    403,
  );
  assert.equal(
    (await call(route + "/connect", { mode: "terminal" }, a.token)).status,
    200,
  );
  assert.equal(
    (await call(route + "/rename", { name: "Renamed PC" }, a.token)).status,
    200,
  );
  assert.equal(
    (
      await call(
        route + "/heartbeat",
        { available: false, deviceToken: device.deviceToken },
        a.token,
      )
    ).status,
    200,
  );
  assert.equal(
    (await call(route + "/connect", { mode: "remote" }, a.token)).status,
    409,
  );
  assert.equal((await call(route + "/remove", {}, a.token)).status, 200);
  assert.equal(
    (await call(route + "/connect", { mode: "remote" }, a.token)).status,
    404,
  );
});
test("source/static routing does not expose device storage or server files; logout invalidates access", async () => {
  assert.equal((await fetch(base + "/data/remote-link.sqlite")).status, 404);
  assert.equal((await fetch(base + "/server/server.mjs")).status, 404);
  assert.equal((await call("/api/config")).body.relay, "disabled");
  assert.equal((await call("/api/logout", {}, a.token)).status, 200);
  assert.equal((await call("/api/me", undefined, a.token)).status, 401);
});

test("single installer channel exposes uncached update metadata and rejects portable/path traversal downloads", async () => {
  assert.equal((await fetch(base + "/api/update")).status, 503);
  const fixture = {
    payload: "signed-payload-fixture",
    signature: "signature-fixture",
  };
  writeFileSync(path.join(dir, "latest.json"), JSON.stringify(fixture));
  const response = await fetch(base + "/api/update");
  assert.equal(response.status, 200);
  assert.equal(response.headers.get("cache-control"), "no-store");
  assert.deepEqual(await response.json(), fixture);
  writeFileSync(
    path.join(dir, "RemoteLink-0.1.3-setup.exe"),
    "installer-fixture",
  );
  const installer = await fetch(base + "/downloads/RemoteLink-0.1.3-setup.exe");
  assert.equal(installer.status, 200);
  assert.equal(await installer.text(), "installer-fixture");
  assert.equal(
    (await fetch(base + "/downloads/RemoteLink-portable.zip")).status,
    404,
  );
  assert.equal((await fetch(base + "/downloads/latest.json")).status, 404);
  assert.equal(
    (await fetch(base + "/downloads/%2e%2e%2fremote-link.sqlite")).status,
    404,
  );
  writeFileSync(path.join(dir, "latest.json"), "x".repeat(16385));
  assert.equal((await fetch(base + "/api/update")).status, 503);
});
