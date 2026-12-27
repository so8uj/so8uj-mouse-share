# Contributing

Bug reports and pull requests are welcome.

## Reporting a problem

Include your Windows version, which PC is Main, and the lines from the Activity box on **both** PCs. Remove anything private first, and never post your sharing password.

## Changing code

1. Fork the repository and create a branch.
2. Run `build.bat test`. All tests must pass.
3. Open a pull request that says what changed and how you tried it.

The app is built with the compiler that ships with Windows, which supports **C# 5 only** (no `$"..."` strings, `?.` or `=>` members). Please keep it free of external dependencies.

Changes to input hooks or the service cannot be covered by the tests, so try them on two real PCs.
