# Fable 5 lessons

Lessons about working with Claude Fable 5 (Claude Code) on this project — agent
workflow, tooling, and environment quirks, as opposed to the domain lessons in
`docs/lessons.md`. Same rules: one lesson per entry, record the why, update rather
than duplicate, delete what proves wrong.

## Fresh-context subagent reviews catch what the author cannot

A subagent spawned with no conversation history found a genuine design contradiction
(no pre-auth carrier for the claimed partner id) and a later one found a missing
metric and an undisclosed durability gap — both invisible from inside the session
that wrote the documents, because the author "knows what was meant." For any
document a reviewer will grade, spawn a fresh-context agent with explicit
verification criteria and a pass/fail-with-evidence format; vague "review this"
prompts produce vague reviews. Accepted findings get folded in with an ADR, but
reviewer mitigations are inputs, not orders — the route-segment-over-header and
400-vs-401 refinements in ADR-0014 improved on the reviewer's literal text.

## Validating Mermaid on WSL2/arm64 needs a browserless parse check

`npx @mermaid-js/mermaid-cli mmdc` fails here: puppeteer's bundled Chromium cannot
launch (WSL2, arm64, no system browser). The working fallback is a parse-only check
in Node — `mermaid` plus `jsdom`, calling `mermaid.parse()` — which validates syntax
without rendering. Pin `jsdom@24`: the latest jsdom is ESM-only and throws
`ERR_REQUIRE_ESM` under the Node 18 on this host. "PARSE OK: flowchart-v2" is the
success signal; rendering correctness still needs a GitHub preview.

## Claude-driven question rounds sharpen requirements, but the human writes the spec

I did the requirements analysis for the webhook myself before involving Claude Code,
and when I was happy with my rough spec I still didn't hand it over right away.
Instead I opened with a prompt of this shape:

> I'm building [project] for [who/why — e.g., "a PAM company partner integration;
> security is the dominant constraint; this is a POC"]. Read the problem below.
> Identify everything missing or ambiguous that would block implementation, and
> every assumption we'd have to make to finish in [timebox]. Ask me your questions
> one topic at a time; don't move to the next topic until I answer.
> [paste problem details]

Claude asked its questions topic by topic, and once they were answered it wrote a
spec to the terminal. That spec missed the level of production readiness I wanted —
the questions alone hadn't surfaced it. My own spec.md did carry that level, so I
saved it to the repo for Claude to review, and a further discussion settled what to
keep given the timebox. The takeaway: having Claude run a question round is a good
idea — it adds things I missed — but I strongly recommend doing the requirements
analysis as a human first. That keeps the human in control of the understanding,
and a human-authored spec.md ensures what the human actually expects is what gets
captured.

## Commands written for the agent must be filter-exact

CLAUDE.md originally said `dotnet test` for the unit/integration tier. That is wrong
the moment the E2E project exists: a bare `dotnet test` would boot the whole Compose
stack on every inner-loop run. Commands destined for an agent (or CI) must encode
the boundary explicitly — `dotnet test --filter "Category!=E2E"` vs
`dotnet test --filter Category=E2E` — because the agent will run exactly what is
written, every time, without the human instinct to notice it is suddenly slow.
