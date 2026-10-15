export function required(name) {
  const value = __ENV[name];
  if (!value || !value.trim()) throw new Error(`Missing required environment variable: ${name}`);
  return value;
}

export const baseUrl = (__ENV.BASE_URL || "http://localhost:5001").replace(/\/$/, "");
if (!/^http:\/\/(localhost|127\.0\.0\.1|\[::1\])(:\d+)?$/.test(baseUrl)) {
  throw new Error("BASE_URL must be a local HTTP loopback address");
}

export const trendStats = ["avg", "min", "med", "p(95)", "p(99)", "max"];

// UUIDs remain unique across VUs and separate k6 executions without external libraries.
export function requestId() {
  return `benchmark-${crypto.randomUUID()}`;
}
