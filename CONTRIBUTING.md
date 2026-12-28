# Contributing

Bug reports and ideas are welcome in Issues.

For code changes:

1. Keep it C# 5, so `build.bat` works with the compiler that comes with Windows.
2. Anything that deletes, moves or recycles must ask `Guard.MayRemove` first (`src/Prefs.cs`).
3. Never tick something by default if a user could miss it.
4. Run **About > Run self-check** before you open a pull request.
