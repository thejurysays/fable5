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

## The doc corpus is what makes agent reviews sharp, not just the prompt

When /simplify and /security-review ran on the slice-1 scaffold, their
fresh-context subagents leaned directly on spec.md, design.md, decisions.md,
CLAUDE.md, and the CHANGELOG to judge the code — and the quality of their
findings traced to that. The security review verified the diff against the
documented security model (ADR-0014's network/secrets posture, spec §4.4's
fail-closed rule) instead of generic best practices, which let it both confirm
real properties and correctly *not* flag documented POC posture (OpenBao dev
mode, the throwaway test password) as findings. The simplify agents knew from
design.md which stubs and interface shapes were intentional contracts, so they
flagged template cruft and duplication without producing "stub does nothing"
noise. The why: a reviewer with no conversation history can only distinguish
deliberate from accidental if the deliberate is written down somewhere it can
read — without the corpus, the same review degrades into either false positives
(flagging intended design) or vagueness (generic checklists). Keeping
spec/design/decisions/changelog current isn't only for the human grader; it is
what lets every future fresh-context agent review against *this project's*
rules instead of guessing.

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

## Revisit CLAUDE.md as soon as the code it describes becomes real

CLAUDE.md was written before any code existed, so it described intentions
("scaffolded in slice 1; see docs/design.md §4") rather than facts. Once the
slice-1 scaffold landed, it needed a pass to fold in what now actually exists:
operational preconditions the commands silently depend on (Docker must be up for
the integration tier; the E2E run self-provisions `.env` but the manual compose
stack does not), and conventions that are invisible or look accidental in the
code (the trailing `public partial class Program` the unit tier needs, the
Category-trait scheme that makes the two test filters partition, the
stub-swap-behind-interfaces contract, the appsettings/example pairing). This
matters because CLAUDE.md is loaded into every future session: anything stale or
missing there is re-derived — or gotten wrong — every single time, and the agent
follows what is written without the human instinct to notice it no longer
matches the repo. Treat CLAUDE.md as a living document: after any slice that
changes commands, layout, or conventions, update it in the same change, keeping
it lean (facts an agent cannot cheaply derive, not restatements of the code).

## Commands written for the agent must be filter-exact

CLAUDE.md originally said `dotnet test` for the unit/integration tier. That is wrong
the moment the E2E project exists: a bare `dotnet test` would boot the whole Compose
stack on every inner-loop run. Commands destined for an agent (or CI) must encode
the boundary explicitly — `dotnet test --filter "Category!=E2E"` vs
`dotnet test --filter Category=E2E` — because the agent will run exactly what is
written, every time, without the human instinct to notice it is suddenly slow.

## Parallel review agents can die to plan usage limits — fold lost angles inline

During the slice-2 /slice-review, two of the four parallel /simplify agents
(efficiency, altitude) were killed mid-run by the plan's session usage limit.
Respawning them would have hit the same wall, so those two angles were reviewed
inline by the main session instead, and the surviving agents' findings were
applied normally. The pattern: treat subagent fan-out as best-effort — when one
dies to a limit rather than a task error, don't retry blindly; cover its angle
inline (noting the self-review bias) and say so in the report. Sequencing the
security-review's identify → filter agents after the limit reset worked fine.
