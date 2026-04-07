# AGENTS.md - AtomPrint Development Guidelines

## Quick Start Commands

```bash
# Build all projects
dotnet build

# Build specific project
dotnet build WebAgent/ZL.Print.WebAgent.csproj
dotnet build ZL.Print/ZL.Print.csproj
dotnet build Tools/StressTester/StressTester.csproj

# Run stress tester (cross-DPI validation)
dotnet run --project Tools/StressTester/StressTester.csproj

# Run cross-DPI consistency test
dotnet run --project Tools/StressTester/StressTester.csproj -- --cross-dpi-test

# Build for release
dotnet build -c Release

# Run tests (if xUnit/NUnit exists)
dotnet test
dotnet test --filter "FullyQualifiedName~TestClassName"
```

## Project Structure

```
AtomPrint/
├── WebAgent/           # ASP.NET Core web API (net10.0)
├── ZL.Print/           # Core library (netstandard2.0)
├── ZL.Print.Sentinel/  # IoT/sentinel service
├── Tools/
│   ├── StressTester/   # Load & visual validation tool
│   └── PrinterSimulator/ # ZPL printer emulator
├── openspec/           # OpenSpec change proposals
└── Docs/               # Documentation
```

## Code Style Guidelines

### Imports & Namespaces
- Sort imports alphabetically within groups
- `System.*` first, then third-party, then project-specific
- Use implicit usings (project has `<ImplicitUsings>enable</ImplicitUsings>`)

### Types & Nullability
- Enable nullable reference types (`<Nullable>enable</Nullable>` in WebAgent)
- Use `?` for nullable types: `string?`, `List<T>?`, `ILogger<T>?`
- Avoid `new List<T>()` pattern when possible

### Naming Conventions
| Element | Convention | Example |
|---------|------------|---------|
| Classes | PascalCase | `LayoutRenderService` |
| Methods | PascalCase | `RenderToBitmap` |
| Private fields | camelCase with `_` prefix | `_logger`, `_calibrationService` |
| Constants | UPPER_SNAKE_CASE | `MM_PER_INCH` |
| Parameters | camelCase | `targetDpi`, `unitToPxScaleFactor` |
| Interfaces | `I` prefix | `ILogger<T>` |

### Method Signatures
```csharp
// Prefer nullable parameters with null-coalescing
public SKBitmap RenderToBitmap(
    AtomLayoutModel layout,
    int targetDpi = 203,
    IDictionary<string, string>? variables = null,
    RenderOptions? options = null)
{
    options ??= RenderOptions.Default;
    // ...
}
```

### Error Handling
- Use `try-catch` with specific exception types
- Log errors with `_logger.LogError(ex, "message")`
- Draw error markers on canvas for rendering failures
- Never expose internal exceptions to callers

### Logging
```csharp
private readonly ILogger<LayoutRenderService> _logger;

// Use structured logging
_logger.LogInformation("Rendering layout: {Width}{Unit}x{Height}{Unit} @ {Dpi} DPI",
    layout.Width, layout.Unit, layout.Height, layout.Unit, targetDpi);

_logger.LogWarning("Dimensions exceed error budget: {WidthError}mm x {HeightError}mm",
    errorBudget.WidthErrorMm, errorBudget.HeightErrorMm);
```

### SkiaSharp Conventions
- Use `SKCanvas`, `SKPaint`, `SKBitmap` for 2D rendering
- Set `IsAntialias = false` for industrial printing
- Use `Math.Round()` for pixel positions
- Dispose resources with `using` statements

### OpenSpec Workflow

**Reference:** `@/openspec/AGENTS.md` for full spec-driven development guidelines

**When to create a proposal:**
- Add features or breaking changes
- Architecture or performance work
- Security pattern updates

**Skip proposal for:**
- Bug fixes (restore spec behavior)
- Typos, formatting, comments
- Dependency updates (non-breaking)
- Tests for existing behavior

## Key Libraries

| Library | Version | Purpose |
|---------|---------|---------|
| SkiaSharp | 2.88.7 | 2D graphics rendering |
| ZXing.Net | 0.16.9 | Barcode/QR code generation |
| Serilog | 4.3.0 | Structured logging |
| Microsoft.Extensions.Logging | 8.0.0 | Logging abstraction |

## Standards for DPI Handling

- Supported DPI values: `203`, `300`, `600`
- Use `MM_PER_INCH = 25.4f` for unit conversion
- Validate DPI with `ValidateDpi()` method
- Support `PhysicalSizeFirst` render mode for cross-device consistency
