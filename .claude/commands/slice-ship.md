Finalise and prepare a completed slice for commit. Run this only after /slice-review has passed (all findings resolved, all three test tiers green).

## Steps

1. **Update CHANGELOG.md**
   - One bullet per meaningful change (added / changed / fixed) under the current version heading.

2. **Bump the version in the .csproj**
   - The version reaches `1.0.0` only when all requirements in docs/spec.md are met.

3. **Update README.md** (if applicable)
   - Add any new setup steps, environment variables, or feature flags introduced in this slice.
   - Skip if nothing changed that affects how a developer runs the project from scratch.

4. **Append any new ADR to docs/decisions.md**

5. **Generate git commands**
   - Display the following for copy/paste — do not run them:

```
git add <specific files changed>
git commit -m "feat: <imperative summary>

<why this change was necessary and any side effects>"
```

6. **Remind**
   - After the commit is completed, remind me to run `/review`.
   - After the slice is merged, remind me to tag it: `git tag v0.x.0`
