import { h, options, type VNode } from "preact";
import { useApp } from "./store";

const NAME = "Sundown";

// A game may carry the name too, and its title is not the app saying it.
const isTitle = (text: string) => useApp.getState().games.some((g) => g.name.includes(NAME) && (text === g.name || (g.name !== NAME && text.includes(g.name))));

/** One span around the whole string, so a flex parent still sees one piece of text. */
function tint(child: unknown): unknown {
  if (Array.isArray(child)) return child.map(tint);
  if (typeof child !== "string" || !child.includes(NAME) || isTitle(child)) return child;
  return h("span", null, ...child.split(NAME).flatMap((part, i) => (i ? [h("span", { class: "name" }, NAME), part] : [part])));
}

const next = options.vnode;
options.vnode = (vnode: VNode) => {
  const props = vnode.props as { class?: string; children?: unknown };
  if (typeof vnode.type === "string" && props.class !== "name" && props.children !== undefined) props.children = tint(props.children) as typeof props.children;
  next?.(vnode);
};
