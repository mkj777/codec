import { X } from "lucide-preact";
import type { ComponentChildren } from "preact";
import { useState } from "react";
import { Button, IconButton, looks, Reveal } from "./parts";
import { type Question as Asked, set, useApp } from "./store";

/** The top line of a dialog or drawer: its name on the text edge, the way out on the right. */
export const Heading = (props: { name: string; label: string; onClose: () => void; children?: ComponentChildren }) => (
  <header class="flex h-14 flex-none items-center gap-4 pr-[18px] pl-6">
    <h2 class="text-[18px] leading-6 font-bold tracking-[-0.27px]">{props.name}</h2>
    <div class="flex min-w-0 flex-1 gap-2">{props.children}</div>
    <IconButton icon={X} label={props.label} class="size-7 text-ink-quiet hover:text-ink" onClick={props.onClose} />
  </header>
);

/** Lines that belong together; a hairline on the text edge keeps groups apart. */
export const Group = (props: { children: ComponentChildren }) => (
  <div class="mx-3 border-t border-line py-2 first:border-t-0 first:pt-0">
    <div class="-mx-3">{props.children}</div>
  </div>
);

/**
 * One line of a popup: what it is on the left, how to change it on the right.
 * With `onClick` the whole line is one control; `checked` makes it a switch, `open` a disclosure.
 */
export function Row(props: {
  name: string;
  note?: ComponentChildren;
  disabled?: boolean;
  checked?: boolean;
  open?: boolean;
  onClick?: () => void;
  children?: ComponentChildren;
}) {
  const look = "flex min-h-14 w-full items-center gap-6 rounded-medium px-3 py-2 text-left";
  const inside = (
    <>
      <span class="min-w-0 flex-1">
        <span class="block text-[14px] leading-5 font-semibold text-ink">{props.name}</span>
        {props.note && <span class="block text-[12.5px] leading-[18px] text-muted">{props.note}</span>}
      </span>
      {props.children}
    </>
  );
  if (!props.onClick) return <div class={look}>{inside}</div>;
  return (
    <button
      role={props.checked === undefined ? undefined : "switch"}
      aria-checked={props.checked}
      aria-expanded={props.open}
      class={`line ${look} transition-[background-color,opacity] duration-150 hover:bg-row-hover active:bg-wash disabled:opacity-40`}
      disabled={props.disabled}
      onClick={props.onClick}
    >
      {inside}
    </button>
  );
}

/** What a line does when it is pressed, said where other lines carry their control. */
export const Verb = (props: { danger?: boolean; children: ComponentChildren }) => (
  <span class={`verb flex h-8 min-w-[76px] flex-none items-center justify-center rounded-small px-3 text-[13px] font-semibold ${props.danger ? looks.warning : looks.quiet}`}>
    {props.children}
  </span>
);

export const Switch = ({ on }: { on: boolean }) => (
  <span class={`switch flex-none ${on ? "on" : ""}`}>
    <span />
  </span>
);

/**
 * The one way Sundown asks: what happens on top, then the answers, the one that does it first.
 * A click elsewhere and Escape take the question back and answer nothing.
 */
export function Question() {
  const question = useApp((s) => s.question);
  const above = useApp((s) => s.panel === "options");
  const [last, setLast] = useState<Asked | null>(null);
  if (question && question !== last) setLast(question);
  const answer = (act?: () => void) => {
    set({ question: null });
    act?.();
  };
  return (
    <Reveal open={!!question} layer class="absolute inset-0 flex items-center justify-center">
      <div class={`absolute inset-0 bg-scrim ${above ? "opacity-60" : ""}`} onClick={() => answer()} />
      {last && (
        <div role="alertdialog" class="popup relative w-[368px] rounded-large p-6">
          <h2 class="text-[18px] leading-6 font-bold tracking-[-0.27px]">{last.title}</h2>
          <p class="mt-2 text-[14px] leading-5 text-ink-soft">{last.text}</p>
          <div class="mt-6 grid grid-cols-2 gap-2">
            <Button kind={last.danger ? "danger" : "primary"} onClick={() => answer(last.answer)}>{last.yes}</Button>
            <Button first={!last.refuse} onClick={() => answer(last.refuse)}>{last.no ?? "Cancel"}</Button>
          </div>
        </div>
      )}
    </Reveal>
  );
}
