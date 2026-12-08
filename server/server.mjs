import http from "node:http";
import { DatabaseSync } from "node:sqlite";
import {
  mkdirSync,
  readFileSync,
  existsSync,
  statSync,
  createReadStream,
} from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import {
  randomBytes,
  scrypt as derive,
  timingSafeEqual,
  createHash,
  createCipheriv,
  createDecipheriv,
} from "node:crypto";
import { promisify } from "node:util";

const scrypt = promisify(derive),
  root = path.dirname(path.dirname(fileURLToPath(import.meta.url)));
const data = process.env.DATA_DIR || path.join(root, "data");
mkdirSync(data, { recursive: true });
const master = Buffer.from(process.env.MASTER_KEY || "", "hex");
if (master.length !== 32)
  throw Error("MASTER_KEY must be 32 random bytes in hexadecimal");
const db = new DatabaseSync(path.join(data, "remote-link.sqlite"));
db.exec(`PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;
CREATE TABLE IF NOT EXISTS users(id TEXT PRIMARY KEY,username TEXT NOT NULL UNIQUE COLLATE NOCASE,salt TEXT NOT NULL,hash TEXT NOT NULL,created INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS sessions(hash TEXT PRIMARY KEY,user_id TEXT REFERENCES users(id),expires INTEGER NOT NULL);
CREATE TABLE IF NOT EXISTS devices(id TEXT PRIMARY KEY,user_id TEXT NOT NULL REFERENCES users(id),name TEXT NOT NULL,peer_id TEXT NOT NULL,token_hash TEXT NOT NULL,secret TEXT NOT NULL,permissions TEXT NOT NULL,last_seen INTEGER NOT NULL,available INTEGER NOT NULL DEFAULT 0,created INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS owned_devices ON devices(user_id);
CREATE UNIQUE INDEX IF NOT EXISTS unique_peer ON devices(peer_id);
CREATE TABLE IF NOT EXISTS audit(id INTEGER PRIMARY KEY,user_id TEXT,device_id TEXT,action TEXT NOT NULL,created INTEGER NOT NULL);
`);
const config = {
  api: process.env.PUBLIC_ORIGIN || "http://127.0.0.1:4339",
  rendezvous: process.env.RENDEZVOUS || "127.0.0.1:21116",
  publicKey: process.env.RENDEZVOUS_KEY || "",
  relay: "disabled",
  engineVersion: "1.5.4",
  engineSha256:
    "9661a978cf138453dfffd6db3140fd5a8775a66c98bc676d247db576388673e0",
};
const digest = (value) => createHash("sha256").update(value).digest("hex");
const fail = (message, status = 400) =>
  Object.assign(new Error(message), { status });
const valid = (s, max) =>
  typeof s === "string" && s.length <= max && !/[\x00-\x1f\x7f]/.test(s);
function encrypt(text) {
  const iv = randomBytes(12),
    c = createCipheriv("aes-256-gcm", master, iv),
    body = Buffer.concat([c.update(text, "utf8"), c.final()]);
  return Buffer.concat([iv, c.getAuthTag(), body]).toString("base64");
}
function decrypt(text) {
  const b = Buffer.from(text, "base64"),
    d = createDecipheriv("aes-256-gcm", master, b.subarray(0, 12));
  d.setAuthTag(b.subarray(12, 28));
  return Buffer.concat([d.update(b.subarray(28)), d.final()]).toString();
}
const now = () => Date.now();
function current(req) {
  const token = /^Bearer ([a-f0-9]{64})$/.exec(
    req.headers.authorization || "",
  )?.[1];
  if (!token) return null;
  return db
    .prepare(
      "SELECT u.id,u.username FROM sessions s JOIN users u ON u.id=s.user_id WHERE s.hash=? AND s.expires>?",
    )
    .get(digest(token), now());
}
const exposed = (d) => ({
  id: d.id,
  name: d.name,
  peerId: d.peer_id,
  permissions: JSON.parse(d.permissions),
  lastSeen: d.last_seen,
  online: !!d.available && d.last_seen > now() - 45000,
});
const audit = (uid, id, action) =>
  db
    .prepare(
      "INSERT INTO audit(user_id,device_id,action,created) VALUES(?,?,?,?)",
    )
    .run(uid, id, action, now());
const buckets = new Map();
function limit(req, kind, max) {
  const ip =
    process.env.TRUST_PROXY === "1" && req.socket.remoteAddress === "127.0.0.1"
      ? req.headers["x-real-ip"] || req.socket.remoteAddress
      : req.socket.remoteAddress;
  const key = ip + ":" + kind;
  let row = buckets.get(key);
  if (!row || row.until < now()) {
    row = { count: 0, until: now() + 60000 };
    buckets.set(key, row);
  }
  if (++row.count > max) throw fail("操作太频繁，请稍后重试", 429);
  if (buckets.size > 5000)
    for (const [k, v] of buckets) if (v.until < now()) buckets.delete(k);
}
async function body(req) {
  let size = 0,
    chunks = [];
  for await (const c of req) {
    size += c.length;
    if (size > 16384) throw fail("请求过大", 413);
    chunks.push(c);
  }
  let b;
  try {
    b = JSON.parse(Buffer.concat(chunks).toString());
  } catch {
    throw fail("请求格式错误");
  }
  if (!b || typeof b !== "object" || Array.isArray(b))
    throw fail("请求格式错误");
  return b;
}
function permission(value) {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw fail("权限格式错误");
  const result = {};
  for (const p of ["remote", "files", "terminal"]) {
    if (typeof value[p] !== "boolean") throw fail("权限格式错误");
    result[p] = value[p];
  }
  return result;
}
const json = (res, status, value) => {
  res.writeHead(status, {
    "Content-Type": "application/json; charset=utf-8",
    "Cache-Control": "no-store",
  });
  res.end(JSON.stringify(value));
};
const server = http.createServer(async (req, res) => {
  res.setHeader("X-Content-Type-Options", "nosniff");
  res.setHeader("Referrer-Policy", "no-referrer");
  res.setHeader("X-Frame-Options", "DENY");
  res.setHeader(
    "Content-Security-Policy",
    "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'",
  );
  try {
    const url = new URL(req.url, "http://localhost");
    if (req.method === "GET" && url.pathname === "/api/health")
      return json(res, 200, { ok: true, app: "remote-link" });
    if (req.method === "GET" && url.pathname === "/api/config")
      return json(res, 200, config);
    if (req.method === "GET" && url.pathname === "/api/update") {
      const file = path.join(
        process.env.DOWNLOAD_DIR || path.join(root, "dist"),
        "latest.json",
      );
      if (!existsSync(file) || statSync(file).size > 16384)
        throw fail("更新信息暂不可用", 503);
      return json(res, 200, JSON.parse(readFileSync(file, "utf8")));
    }
    if (req.method === "GET" && url.pathname === "/") {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      res.end(readFileSync(path.join(root, "server", "index.html")));
      return;
    }
    if (req.method === "GET" && url.pathname.startsWith("/downloads/")) {
      const name = url.pathname.slice("/downloads/".length);
      if (
        !["RemoteLink-setup.exe", "RemoteLink-source.zip"].includes(name) &&
        !/^RemoteLink-\d{1,4}\.\d{1,4}\.\d{1,4}-setup\.exe$/.test(name)
      )
        throw fail("文件不存在", 404);
      const file = path.join(
        process.env.DOWNLOAD_DIR || path.join(root, "dist"),
        name,
      );
      if (!existsSync(file)) throw fail("安装包正在准备", 404);
      res.writeHead(200, {
        "Content-Type": "application/octet-stream",
        "Content-Length": statSync(file).size,
        "Content-Disposition": `attachment; filename="${name}"`,
      });
      createReadStream(file).pipe(res);
      return;
    }
    if (req.method === "GET" && url.pathname === "/api/me") {
      const user = current(req);
      if (!user) throw fail("请登录", 401);
      return json(res, 200, { user });
    }
    if (req.method === "GET" && url.pathname === "/api/devices") {
      const user = current(req);
      if (!user) throw fail("请登录", 401);
      return json(res, 200, {
        devices: db
          .prepare(
            "SELECT * FROM devices WHERE user_id=? ORDER BY created DESC",
          )
          .all(user.id)
          .map(exposed),
      });
    }
    if (req.method !== "POST") throw fail("接口不存在", 404);
    if (
      req.headers.origin &&
      req.headers.origin !== config.api &&
      req.headers.origin !== `http://${req.headers.host}`
    )
      throw fail("请求来源不允许", 403);
    if (!req.headers["content-type"]?.startsWith("application/json"))
      throw fail("需要 JSON 请求", 415);
    limit(req, "write", 120);
    const b = await body(req);
    if (["/api/register", "/api/login"].includes(url.pathname)) {
      limit(req, "auth", 12);
      if (
        !valid(b.username, 32) ||
        !b.username.trim() ||
        !/^[-\p{L}\p{N}_.]{3,32}$/u.test(b.username.trim()) ||
        typeof b.password !== "string" ||
        b.password.length < 10 ||
        b.password.length > 128
      )
        throw fail("用户名 3–32 字，密码至少 10 位");
      let row = db
        .prepare("SELECT * FROM users WHERE username=?")
        .get(b.username.trim());
      if (url.pathname === "/api/register") {
        limit(req, "signup", 4);
        if (row) throw fail("用户名已存在", 409);
        const salt = randomBytes(16).toString("hex"),
          hash = (await scrypt(b.password, salt, 64)).toString("hex"),
          id = randomBytes(16).toString("hex");
        try {
          db.prepare("INSERT INTO users VALUES(?,?,?,?,?)").run(
            id,
            b.username.trim(),
            salt,
            hash,
            now(),
          );
        } catch {
          throw fail("用户名已存在", 409);
        }
        row = { id, username: b.username.trim() };
        audit(row.id, null, "register");
      } else {
        const hash = await scrypt(
          b.password,
          row?.salt || "missing-user-salt",
          64,
        );
        if (!row || !timingSafeEqual(hash, Buffer.from(row.hash, "hex")))
          throw fail("用户名或密码不正确", 401);
      }
      const token = randomBytes(32).toString("hex");
      db.prepare("DELETE FROM sessions WHERE expires<?").run(now());
      db.prepare("INSERT INTO sessions VALUES(?,?,?)").run(
        digest(token),
        row.id,
        now() + 30 * 86400000,
      );
      return json(res, 200, {
        token,
        user: { id: row.id, username: row.username },
      });
    }
    const user = current(req);
    if (!user) throw fail("登录已失效，请重新登录", 401);
    if (url.pathname === "/api/logout") {
      db.prepare("DELETE FROM sessions WHERE hash=?").run(
        digest(req.headers.authorization.slice(7)),
      );
      return json(res, 200, { ok: true });
    }
    if (url.pathname === "/api/devices/register") {
      if (
        !valid(b.name, 48) ||
        !b.name.trim() ||
        typeof b.peerId !== "string" ||
        !/^\d{6,16}$/.test(b.peerId) ||
        typeof b.password !== "string" ||
        b.password.length < 24 ||
        b.password.length > 128
      )
        throw fail("设备参数错误，请先配置远控引擎");
      const permissions = permission(b.permissions);
      if (
        db
          .prepare("SELECT COUNT(*) n FROM devices WHERE user_id=?")
          .get(user.id).n >= 30
      )
        throw fail("一个账号最多绑定 30 台设备");
      const other = db
        .prepare("SELECT user_id FROM devices WHERE peer_id=?")
        .get(b.peerId);
      if (other && other.user_id !== user.id)
        throw fail("该设备已绑定其他账号", 409);
      if (other) throw fail("该设备已绑定，请使用现有设备身份或先解绑", 409);
      const id = randomBytes(16).toString("hex"),
        deviceToken = randomBytes(32).toString("hex");
      db.prepare("INSERT INTO devices VALUES(?,?,?,?,?,?,?,?,?,?)").run(
        id,
        user.id,
        b.name.trim(),
        b.peerId,
        digest(deviceToken),
        encrypt(b.password),
        JSON.stringify(permissions),
        now(),
        0,
        now(),
      );
      audit(user.id, id, "device_bound");
      return json(res, 201, { id, deviceToken });
    }
    const match =
      /^\/api\/devices\/([a-f0-9]{32})\/(heartbeat|connect|remove|rename|permissions)$/.exec(
        url.pathname,
      );
    if (!match) throw fail("接口不存在", 404);
    const [, id, action] = match,
      device = db
        .prepare("SELECT * FROM devices WHERE id=? AND user_id=?")
        .get(id, user.id);
    if (!device) throw fail("设备不存在或不属于当前账号", 404);
    if (action === "heartbeat" || action === "permissions") {
      if (
        typeof b.deviceToken !== "string" ||
        !timingSafeEqual(
          Buffer.from(digest(b.deviceToken)),
          Buffer.from(device.token_hash),
        )
      )
        throw fail("设备身份不正确", 403);
      if (action === "permissions") {
        db.prepare("UPDATE devices SET permissions=? WHERE id=?").run(
          JSON.stringify(permission(b.permissions)),
          id,
        );
        return json(res, 200, { ok: true });
      }
      if (typeof b.available !== "boolean") throw fail("设备状态格式错误");
      db.prepare("UPDATE devices SET last_seen=?,available=? WHERE id=?").run(
        now(),
        b.available ? 1 : 0,
        id,
      );
      return json(res, 200, { ok: true });
    }
    if (action === "rename") {
      if (!valid(b.name, 48) || !b.name.trim())
        throw fail("设备名称为 1–48 字");
      db.prepare("UPDATE devices SET name=? WHERE id=?").run(b.name.trim(), id);
      return json(res, 200, { ok: true });
    }
    if (action === "remove") {
      db.prepare("DELETE FROM devices WHERE id=?").run(id);
      audit(user.id, id, "device_removed");
      return json(res, 200, { ok: true });
    }
    const mode = b.mode;
    if (!["remote", "files", "terminal", "virtual"].includes(mode))
      throw fail("连接类型不支持");
    if (!exposed(device).online)
      throw fail("设备离线，请在被控电脑打开客户端", 409);
    const permissions = JSON.parse(device.permissions),
      required = mode === "virtual" ? "remote" : mode;
    if (!permissions[required]) throw fail("被控端未启用此权限", 403);
    audit(user.id, id, "connect_" + mode);
    return json(res, 200, {
      peerId: device.peer_id,
      password: decrypt(device.secret),
      mode,
      rendezvous: config.rendezvous,
      publicKey: config.publicKey,
      transport: "direct-only",
    });
  } catch (e) {
    if (!res.headersSent)
      json(res, e.status || 500, {
        error: e.status ? e.message : "服务暂时不可用",
      });
    else res.end();
  }
});
server.requestTimeout = 15000;
server.headersTimeout = 10000;
server.listen(
  Number(process.env.PORT || 4339),
  process.env.HOST || "127.0.0.1",
  () => console.log("RemoteLink listening", server.address().port),
);
for (const signal of ["SIGTERM", "SIGINT"])
  process.on(signal, () =>
    server.close(() => {
      db.close();
      process.exit(0);
    }),
  );
