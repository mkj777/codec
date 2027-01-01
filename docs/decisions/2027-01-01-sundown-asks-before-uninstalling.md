# Sundown asks before it hands an uninstall to Steam

Steam has a confirmation of its own, but it is not proven that `steam://uninstall/<id>` always shows it, and trying it would have meant removing a real game. A question too many is better than a game lost to a wrong click. If Steam turns out to ask every time, the question in `uninstall` in `ui/src/store.ts` goes.
