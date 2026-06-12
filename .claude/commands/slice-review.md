Run the end-of-slice quality gate. Execute these steps in order and stop if any step surfaces issues that need resolution before proceeding.

## Steps

1. **Run /simplify**
   - Apply all simplification findings to the working tree before moving on.

2. **Run /security-review**
   - Apply or document all security findings before moving on.
   - Infeasible findings go to docs/decisions.md with a code comment at the relevant location.

3. **Run all three test tiers** (steps 1–2 mutate the working tree, so this comes last)
   - `dotnet build`
   - `dotnet test --filter "Category!=E2E"`
   - `dotnet test --filter Category=E2E`
   - All must pass. If anything fails, fix and re-run the failed tier before reporting.

4. **Report**
   - Summarise what simplify changed, what security-review found, and the test results.
   - State explicitly: "Ready to run /slice-ship" or list what still needs resolution.
