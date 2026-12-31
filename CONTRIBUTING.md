# Contributing to DisplayFlow

Thank you for contributing to **DisplayFlow**!

## Development Setup

1. Install Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Build in Release mode:
   ```powershell
   dotnet build -c Release
   ```
3. Run the read-only verification test before submitting a PR (does not modify your live display, wallpaper, or audio configuration):
   ```powershell
   .\bin\Release\net10.0-windows\DisplayFlow.exe --verify=report.txt
   ```

## Guidelines

- Never hardcode monitor model names, EDID hardware IDs, or user paths.
- Keep `RunReadOnlyVerify` strictly read-only.
- Ensure `dotnet build -c Release` finishes with **0 warnings and 0 errors**.
