# Operation Iron Span

A post-license endgame campaign mod for Derail Valley: a supply-chain storyline that
unlocks new licenses step by step, ending with the Kestrel Gorge Viaduct and Site K-7.

Design docs:
- Storyline: https://claude.ai/artifact/7rszZHJQCDa1f3kmGgumCx
- Technical architecture: https://claude.ai/artifact/SpeesQWptAbxsBDQTKMa3Z

## Status
Development. Spike 1 (save key) passed. Spike 2 (custom cargo) passed. Current milestone: **Spike 3, TrackPlacer job track** (see [docs/TESTING-Spike3.md](docs/TESTING-Spike3.md)).

## Rules the code follows
- A true Unity Mod Manager mod: removable with no impact on vanilla.
- All mod data lives under one key, `ironSpan`, in the vanilla save. Nothing else in the
  vanilla save is changed. **Prepare for removal** (in the mod panel) strips it.
- No custom cars, cargo or jobs leak into vanilla lists.

## Building
Requirements: .NET SDK 8 or later (builds the `net48` target) and Derail Valley with
Unity Mod Manager installed.

```
dotnet build src/IronSpan -c Release
```

On Windows the build installs the mod into `<game>\Mods\IronSpan` automatically.
If the game isn't in the default Steam folder, create `Directory.Build.props.user`
in the repo root (see `Directory.Build.props`). Game DLLs are referenced from the game
folder and never committed.

## Layout
- `src/IronSpan/Main.cs`: UMM entry point and settings panel.
- `src/IronSpan/Save/`: Save Guard (the `ironSpan` save key), the state it stores, and the mod-cargo guard.
- `src/IronSpan/Cargo/`: Iron Span cargos; `Packs/` holds Custom Cargo `cargo.json` packs.
- `docs/`: test plans for each milestone.
