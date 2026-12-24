import type { GameRecord } from "./native";

export function size(bytes: number) {
  const megabytes = bytes / 1024 / 1024;
  if (megabytes < 1024) return `${Math.round(megabytes)} MB`;
  const gigabytes = megabytes / 1024;
  return gigabytes < 1024 ? `${gigabytes.toFixed(1)} GB` : `${(gigabytes / 1024).toFixed(1)} TB`;
}

const months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

/** "Mar 07, 2024"; empty for a date that is missing or was never set. */
export function date(value: unknown) {
  const [year, month, day] = String(value ?? "").slice(0, 10).split("-");
  return Number(year) > 1 && day ? `${months[Number(month) - 1]} ${day}, ${year}` : "";
}

export function playtime(seconds: unknown) {
  const hours = Number(seconds) / 3600;
  if (!(hours > 0)) return "";
  const halves = Math.max(1, Math.round(hours * 2));
  const whole = Math.floor(halves / 2);
  return `${whole || ""}${halves % 2 ? "½" : ""} ${halves <= 2 ? "Hour" : "Hours"}`;
}

export const count = (value: number) => String(value).replace(/\B(?=(\d{3})+$)/g, ",");

export function controller(game: GameRecord) {
  const level = game.ControllerSupport;
  if (level === "Full" || level === 1) return "Full support";
  if (level === "Partial" || level === 2) return "Partial support";
  return level === "NotListed" || level === 3 ? "No support listed" : "";
}

const systems: [RegExp, string, string][] = [
  [/windows|^pc$/i, "windows_logo.png", "Windows"],
  [/playstation/i, "playstation_logo.png", "PlayStation"],
  [/xbox/i, "xbox_logo.png", "Xbox"],
  [/switch/i, "NintendoSwitch_logo.png", "Nintendo Switch"],
  [/mac/i, "MacOS_logo.png", "Mac"],
  [/linux/i, "linux_logo.png", "Linux"],
  [/^ios$/i, "iOS_logo.png", "iOS"],
  [/android/i, "android_logo.png", "Android"],
];

export const platforms = (names: unknown) =>
  systems.filter(([pattern]) => Array.isArray(names) && names.some((name) => pattern.test(name))).map(([, file, name]) => ({ file, name }));
