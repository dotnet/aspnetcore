# Skill evaluations

Before creating or changing a Vally evaluation:

- Confirm the target Vally version. Research the relevant official documentation, installed CLI help, and repository examples. Check the matching release's source or schema when those references disagree or do not cover the behavior.
- Prefer documented native Vally features. Do not invent options or add a wrapper, custom runner, or other glue unless you have established a concrete gap in the built-in features.
- If behavior is uncertain, verify it with the smallest no-model probe, such as linting, a dry run, or an offline setup check. If the native approach is blocked, record the version, command, and observed limitation instead of guessing or silently substituting a workaround.
