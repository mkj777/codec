import type { GameRecord } from "./native";

export function size(bytes: number) {
  const megabytes = bytes / 1024 / 1024;
  if (megabytes < 1024) return `${Math.round(megabytes)} MB`;
  const gigabytes = megabytes / 1024;
  return gigabytes < 1024 ? `${gigabytes.toFixed(1)} GB` : `${(gigabytes / 1024).toFixed(1)} TB`;
}

/** "2.5/6.3 GB": both in the unit of the whole. */
export function sizeOf(done: number, total: number) {
  const whole = size(total);
  const [number, unit] = whole.split(" ");
  const bytes = { MB: 1024 ** 2, GB: 1024 ** 3, TB: 1024 ** 4 }[unit] ?? 1;
  return `${(done / bytes).toFixed(number.includes(".") ? 1 : 0)}/${whole}`;
}

export const speed = (bytes: number) => `${(bytes / 1024 / 1024).toFixed(1)} MB/s`;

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

/** In the order of ControllerSupportLevel in Codec.Core. */
const support = ["", "No support listed", "Partial support", "Full support"];

export const controller = (game: GameRecord) => support[Number(game.ControllerSupport ?? 0)] ?? "";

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
