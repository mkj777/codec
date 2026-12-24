import { useMemo } from "react";
import { create } from "zustand";

export type Game = {
  id: string;
  name: string;
  source: string;
  installed: boolean;
  favourite: boolean;
  cover: string | null;
  hero: string | null;
  logo: string | null;
  icon: string | null;
  publisher: string | null;
  developer: string | null;
  genres: string[];
  released: string | null;
  price: string | null;
  discount: number;
  fullPrice: string | null;
  description: string | null;
  achievements: number;
  platforms: string[];
  hours: number;
  lastPlayed: string | null;
  mainStory: number;
  completionist: number;
  sizeGb: number;
  added: string | null;
};

export type View = "all" | "installed" | "recent";
export type Order = "name" | "size" | "added";
export type Design = "classic" | "codec";
export type Panel = "filter" | "options" | null;

type State = {
  games: Game[];
  view: View;
  order: Order;
  descending: boolean;
  sources: string[];
  query: string;
  rail: boolean;
  game: string | null;
  panel: Panel;
  menu: { game: string; x: number; y: number } | null;
  design: Design;
};

export const useApp = create<State>()(() => ({
  games: [],
  view: "installed",
  order: "name",
  descending: false,
  sources: [],
  query: "",
  rail: true,
  game: null,
  panel: null,
  menu: null,
  design: "classic",
}));

export const set = useApp.setState;

export function toggleFavourite(id: string) {
  set((s) => ({ games: s.games.map((g) => (g.id === id ? { ...g, favourite: !g.favourite } : g)), menu: null }));
}

const byName = (a: Game, b: Game) => {
  const [left, right] = [a.name.toLowerCase(), b.name.toLowerCase()];
  return left < right ? -1 : left > right ? 1 : 0;
};
const comparers: Record<Order, (a: Game, b: Game) => number> = {
  name: byName,
  size: (a, b) => b.sizeGb - a.sizeGb,
  added: (a, b) => (b.added ?? "").localeCompare(a.added ?? ""),
};

/** The games the rail and the shelf show, in order. */
export function useShown(): Game[] {
  const { games, view, order, descending, sources, query } = useApp();
  return useMemo(() => {
    const needle = query.trim().toLowerCase();
    let shown = games.filter(
      (g) =>
        (view !== "installed" || g.installed) &&
        (view !== "recent" || g.lastPlayed) &&
        (!sources.length || sources.includes(g.source)) &&
        (!needle || g.name.toLowerCase().includes(needle)),
    );
    if (view === "recent") {
      return shown.sort((a, b) => b.lastPlayed!.localeCompare(a.lastPlayed!)).slice(0, 12);
    }
    shown = shown.sort(comparers[order]);
    return descending ? shown.reverse() : shown;
  }, [games, view, order, descending, sources, query]);
}
