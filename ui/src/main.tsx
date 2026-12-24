import { render } from "react";
import "./app.css";
import { App } from "./App";
import { kept, loadLibrary } from "./native";
import { set, useApp } from "./store";

globalThis.keep = () => JSON.stringify(useApp.getState());
if (kept) set(JSON.parse(kept));
else loadLibrary().then((games) => set({ games }));
render(<App />, document.getElementById("root")!);
