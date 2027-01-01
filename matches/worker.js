// The door to the matches. Each match is kept by an object of its own, which has
// the container play it and stores what comes back. The container can stop at any
// time without losing anything, and sleeps while nobody plays.
import { DurableObject } from "cloudflare:workers";

const LETTERS = "ACDEFGHJKLMNPQRTUVWXY";
const DAY = 24 * 60 * 60 * 1000;
const no = (status, error) => Response.json({ error }, { status });

async function same(a, b) {
  const [x, y] = await Promise.all([a, b].map((s) => crypto.subtle.digest("SHA-256", new TextEncoder().encode(s))));
  return crypto.subtle.timingSafeEqual(x, y);
}

export default {
  async fetch(request, env) {
    const path = new URL(request.url).pathname;
    if (path === "/health") return new Response("ok");
    if (request.method !== "POST") return no(404, "Nothing here.");
    const from = request.headers.get("CF-Connecting-IP") ?? "";
    if (!(await env.PLAYS.limit({ key: from })).success) return no(429, "Too many requests. Wait a moment.");

    const body = await request.text();
    if (body.length > 2000) return no(413, "Too long.");
    let ask;
    try {
      ask = JSON.parse(body);
    } catch {
      return no(400, "That makes no sense.");
    }
    if (!ask || typeof ask !== "object") return no(400, "That makes no sense.");

    if (path === "/match") {
      const key = (request.headers.get("Authorization") ?? "").replace("Bearer ", "");
      const code = key.split(".")[0];
      if (!/^[A-Z]{5}$/.test(code)) return no(401, "That match is gone.");
      return env.MATCHES.getByName(code).turn("/play", { key, ask });
    }

    // Only the app can make matches or join them.
    if (!env.STRIFE_KEY || !(await same(request.headers.get("X-Strife-Key") ?? "", env.STRIFE_KEY))) return no(403, "This app is out of date.");
    if (!(await env.DOOR.limit({ key: from })).success) return no(429, "Too many tries. Wait a minute.");
    if (path === "/matches") {
      for (let tries = 0; tries < 5; tries++) {
        const code = [...crypto.getRandomValues(new Uint32Array(5))].map((n) => LETTERS[n % LETTERS.length]).join("");
        const answer = await env.MATCHES.getByName(code, { locationHint: "wnam" }).turn("/make", { code, ask });
        if (answer.status !== 410) return answer;
      }
      return no(503, "Try again.");
    }
    const join = path.match(/^\/matches\/([a-z]{5})\/join$/i);
    if (join) return env.MATCHES.getByName(join[1].toUpperCase()).turn("/join", { ask });
    return no(404, path.startsWith("/matches/") ? "No match has that code." : "Nothing here.");
  },
};

/** One match, kept as text. */
export class Match extends DurableObject {
  last = Promise.resolve();

  /** One thing after another, or two players at once would undo each other. */
  turn(path, job) {
    const mine = this.last.then(() => this.take(path, job));
    this.last = mine.catch(() => {});
    return mine;
  }

  async take(path, job) {
    this.kept ??= await this.ctx.storage.get("match");
    if (path === "/make" && this.kept) return no(410, "Taken.");
    if (path !== "/make" && !this.kept) return path === "/join" ? no(404, "No match has that code.") : no(401, "That match is gone.");
    const sent = JSON.stringify(job);
    const text = this.kept ? `${sent.slice(0, -1)},"kept":${this.kept}}` : sent;
    let turn;
    try {
      const answer = await this.env.PLAYER.getByName("one", { locationHint: "wnam" }).fetch(`http://player${path}`, { method: "POST", body: text, headers: { "Content-Type": "application/json" } });
      if (!answer.ok) throw new Error(`${path} gave ${answer.status}`);
      turn = await answer.json();
    } catch (e) {
      console.error(e);
      return no(503, "The match is waking up. Trying again");
    }
    if (turn.kept) {
      this.kept = JSON.stringify(turn.kept);
      await this.ctx.storage.put("match", this.kept);
      // Gone a week after anybody last looked at it.
      if (!this.tidied || Date.now() - this.tidied > DAY / 24) {
        this.tidied = Date.now();
        await this.ctx.storage.setAlarm(Date.now() + 7 * DAY);
      }
    }
    return Response.json(turn.body, { status: turn.status });
  }

  async alarm() {
    await this.ctx.storage.deleteAll();
    this.kept = undefined;
  }
}

/** Runs the container with the rules in it. */
export class Player extends DurableObject {
  static rest = 3 * 60 * 1000; // how long it stays up after the last request

  constructor(ctx, env) {
    super(ctx, env);
    if (ctx.container?.running) ctx.blockConcurrencyWhile(() => ctx.container.setInactivityTimeout(Player.rest));
  }

  /** The container can be gone at any moment. It keeps nothing, so asking twice does no harm. */
  async fetch(request) {
    const [url, body] = [request.url, await request.text()];
    for (let tries = 1; ; tries++) {
      try {
        this.starting ??= this.start().finally(() => (this.starting = undefined));
        await this.starting;
        return await this.ctx.container.getTcpPort(8080).fetch(url, { method: "POST", body, headers: { "Content-Type": "application/json" } });
      } catch (e) {
        this.up = false;
        if (tries === 3) throw e;
        console.warn(`try ${tries}: ${e.message}`);
      }
    }
  }

  async start() {
    const c = this.ctx.container;
    if (c.running && this.up) return;
    this.up = false;
    // It may say it runs when it no longer answers; then it has to go first.
    if (c.running && !(await this.answers(5))) await c.destroy().catch(() => {});
    if (!c.running) {
      c.start({ enableInternet: false });
      this.ctx.waitUntil(c.monitor().catch((e) => console.warn(e.message)).finally(() => (this.up = false)));
    }
    await c.setInactivityTimeout(Player.rest);
    if (!(await this.answers(100))) throw new Error("the container did not start");
    this.up = true;
  }

  async answers(tries) {
    for (let i = 0; i < tries; i++) {
      try {
        const r = await this.ctx.container.getTcpPort(8080).fetch("http://player/health", { signal: AbortSignal.timeout(1000) });
        await r.body?.cancel();
        if (r.ok) return true;
      } catch {} // not listening yet
      await scheduler.wait(200);
    }
    return false;
  }
}
