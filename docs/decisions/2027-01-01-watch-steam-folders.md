# Sundown watches Steam's library folders while it runs

Windows reports a write in a folder without any polling, and the manifests there are what every other check reads too, so a game cannot look installed in one place and not in another. Steam's registry entries would need only one watch for all libraries, but nothing says when Steam writes them. The price: while Sundown runs, it holds each library folder open, so Windows may refuse to eject a removable drive with a Steam library on it until Sundown is quit, as it does while Steam runs.
