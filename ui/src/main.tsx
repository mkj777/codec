import { render } from "react";
import "./app.css";
import "./name";
import { App } from "./App";
import { kept, listen, start } from "./native";
import { begin, collect, set, useApp } from "./store";

globalThis.keep = () => JSON.stringify({ ...useApp.getState(), quiet: true });
listen(collect);
if (kept) set(JSON.parse(kept));
else start().then(begin);
render(<App />, document.getElementById("root")!);
