---
description: Instructions for folder 'src\Components'
applyTo: "src/Components/**"
---

Follow the instructions in [src/Components/AGENTS.md](../../src/Components/AGENTS.md) when working on issues in the Components area.
- WebAssembly clients can run with narrower globalization data than the server, including invariant globalization, sharded ICU, or hybrid globalization modes. When restoring server-persisted globalization values during WebAssembly startup or hydration, fall back safely if the client lacks the required data instead of throwing and aborting activation.
