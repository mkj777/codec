import type { Game } from "./store";

declare global {
  /** Present when the interface runs in the native window, absent in a browser. */
  var native: { invoke(name: string, value?: unknown): string | undefined } | undefined;
  /** Called before a live reload; what it returns is `kept` in the next version of the interface. */
  var keep: (() => string) | undefined;
}

export const kept = globalThis.native?.invoke("kept");

export async function loadLibrary(): Promise<Game[]> {
  if (!globalThis.native) return (await fetch("/library.json")).json();
  return JSON.parse(native?.invoke("library") ?? "[]");
}

export const windowAction = (action: "minimize" | "maximize" | "close") => void globalThis.native?.invoke("window", action);

/** What the native picture decoder reports with a load event. */
export type PictureTones = { accent?: string; top?: number; corner?: number };
