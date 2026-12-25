import { set } from "./store";

const directions: Record<string, [number, number]> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };

/**
 * Moves the keyboard to the nearest control in the direction of an arrow key, within the topmost layer.
 * A gap beside that direction counts three times as much as one ahead, and centres that differ count a little.
 * A row of tabs is entered at the open one, and moving along it opens the next.
 */
export function walk(key: string) {
  const [dx, dy] = directions[key] ?? [0, 0];
  const at = document.activeElement as HTMLElement;
  if ((!dx && !dy) || (dx && at.localName === "input")) return;
  const layer = [...document.querySelectorAll("[data-layer]")].pop();
  const reachable = (el: Element) => !el.closest("[inert]") && (!layer || layer.contains(el));
  const lost = at === document.body || !reachable(at);
  const fromTab = at.getAttribute("role") === "tab";
  const from = at.getBoundingClientRect();
  let next: HTMLElement | undefined;
  let nearest = Infinity;
  for (const el of document.querySelectorAll<HTMLElement>("button, input")) {
    if (el === at || el.hasAttribute("disabled") || el.getAttribute("tabindex") === "-1") continue;
    const intoTabs = !fromTab && el.getAttribute("role") === "tab";
    if (intoTabs && el.getAttribute("aria-selected") === "false") continue;
    const to = (intoTabs ? el.parentElement! : el).getBoundingClientRect();
    if (!to.width) continue;
    if (lost) {
      if (to.bottom <= 0 || !reachable(el) || !(layer || el.closest("main"))) continue;
      next = el;
      break;
    }
    const [left, right, up, down] = [from.left - to.right, to.left - from.right, from.top - to.bottom, to.top - from.bottom];
    const ahead = dx ? (dx > 0 ? right : left) : dy > 0 ? down : up;
    const beside = dx ? Math.max(0, up, down) : Math.max(0, left, right);
    const off = dx ? from.top + from.bottom - to.top - to.bottom : from.left + from.right - to.left - to.right;
    const distance = ahead + beside * 3 + Math.abs(off) / 10;
    if (ahead < -4 || distance >= nearest || !reachable(el)) continue;
    [next, nearest] = [el, distance];
  }
  next?.focus();
  if (fromTab && next?.getAttribute("role") === "tab") next.click();
}

/** Opens the menu of a game: with the right button at the pointer, with the Menu key or Shift+F10 at the control. */
export const menuOn = (game: string) => ({
  onContextMenu: (e: MouseEvent) => {
    e.preventDefault();
    e.stopPropagation();
    set({ menu: { game, x: e.clientX, y: e.clientY } });
  },
  onKeyDown: (e: KeyboardEvent) => {
    if (!(e.shiftKey && e.key === "F10") && e.key !== "ContextMenu") return;
    const box = (e.currentTarget as Element).getBoundingClientRect();
    set({ menu: { game, x: box.left + 24, y: box.top + 24 } });
  },
});
