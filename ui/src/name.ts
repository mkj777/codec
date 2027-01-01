import { h, options, type VNode } from "preact";

const NAME = "Sundown";

/** One span around the whole string, so a flex parent still sees one piece of text. */
function tint(child: unknown): unknown {
  if (Array.isArray(child)) return child.map(tint);
  if (typeof child !== "string" || !child.includes(NAME)) return child;
  return h("span", null, ...child.split(NAME).flatMap((part, i) => (i ? [h("span", { class: "name" }, NAME), part] : [part])));
}

const next = options.vnode;
options.vnode = (vnode: VNode) => {
  const props = vnode.props as { class?: string; "data-own"?: boolean; children?: unknown };
  if (typeof vnode.type === "string" && props.class !== "name" && !props["data-own"] && props.children !== undefined) props.children = tint(props.children) as typeof props.children;
  next?.(vnode);
};
