---
description: Instructions for folder 'src\Components'
applyTo: "src/Components/**"
---

When working on issues in the Components area, follow the instructions in
[src/Components/AGENTS.md](../../src/Components/AGENTS.md) and consult the relevant sections of the
[Blazor and Components guidance](../../docs/BlazorComponentsGuidance.md).

For Components Server behavior, including shared code used by the server, also follow
[Components Server instructions](components.server.instructions.md).
- WebAssembly clients can run with narrower globalization data than the server, including invariant globalization, sharded ICU, or hybrid globalization modes. When restoring server-persisted globalization values during WebAssembly startup or hydration, fall back safely if the client lacks the required data instead of throwing and aborting activation.
