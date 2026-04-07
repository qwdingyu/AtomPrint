# AtomPrint Rendering Engine Analysis & Unification

## 1. Problem Statement
The rendering engine currently suffers from inconsistencies between:
1.  **Web Design Units (Web/Screen)**: Typically 96 DPI, simplified "px".
2.  **Physical Print Standard**: 203 DPI (8 dpmm) or 300 DPI (11.8 dpmm).
3.  **Font Metrics Discrepancies**: Difference between Windows/Mac/Linux font definitions for "12pt".

Users observe:
*   Text overlap on CJK labels (Mac/Linux host specific).
*   Barcodes being squashed (1D vs 2D conflict).
*   Inconsistent perceived sizes (Scaling factors flux).

## 2. Root Cause Analysis

### 2.1 Coordinate System & Scaling
The current logic uses a flexible `CalculateScaleFactor` that interprets "mm" as `DPI/25.4` but also attempts to handle `pt` or `px`.
Crucially, `CalculateDimensions` logic is split between "PhysicalFirst" and "BarcodeOptimized".
The scaling factor `dpi / 25.4f` means:
*   At 203 DPI, 1mm = 8 pixels.
*   80mm Label = 640 pixels.

### 2.2 Font Sizing (The "108 vs 96 vs 72" Conflict)
Standard typography: `1 pt = 1/72 inch`.
Modern Web/CSS: `1 px = 1/96 inch`.
If a user specifies `fontSize: 12`:
*   In Web Editor (96 DPI): `12 units` = 12px (approx 3.175mm).
*   In Physical Print (72 DPI logic): `12 units` = 12pt (approx 4.23mm).
*   **Conflict**: Web users expect ~3mm text. Print logic delivers ~4.2mm text. **This causes overlap.**

**Previous Fixes**:
*   We tried `dpi / 96.0f` (Standard Web).
*   We tweaked to `dpi / 108.0f` (To compensate for Mac font ascent).

**Definitive Solution**:
We must standardise on the **Visual Reference**: The Web Editor.
The rendering engine **Reference DPI** shall be **96.0**.
However, to solve overlaps safely across platforms, we must implement **Explicit Line Height** or **Safe Bounding Box** logic, rather than relying on `FontMetrics.Ascent` blind trust on Mac.

### 2.3 Barcode Sizing
*   **1D Barcodes**: Must be **Integer Module Widths** horizontally to be scannable (crisp edges). Vertical height should fill the requested area.
*   **2D Barcodes**: Must be **Square Modules** (Aspect Ration 1:1).

**Current Issue**:
`Draw1DMatrixOptimized` and `Draw2DMatrixOptimized` were introduced.
*   `Draw2D` correctly enforces aspect ratio (now verified "Square").
*   However, if `w` is large (e.g., 20mm) and `h` is constrained (3mm), `Draw2D` creates a small 3x3mm code. Users might want it "bigger" (but that would distort it).

### 2.4 Text Overlap (CJK)
The user's layout specifies absolute Y positions (e.g., Y=18, Y=28, Gap=10).
If font size is effective 4.2mm, layout fits.
If font size is effective 6mm (Mac Font issue?), layout overlaps.
**Solution**: Implement strict `unitToPx` scaling for fonts based primarily on **Height constraints** or a fixed **Web-Safe Ratio**.

## 3. The Unified Rendering Strategy

We will rewrite the critical sections of `LayoutRenderService` to follow these strict rules:

### Rule 1: The "96 DPI" Truth
All "unit-less" sizes (FontSize) are treated as Web Pixels (96 DPI).
`ScaleFactor = TargetDPI / 96.0f`.
Example: User says `FontSize=12`.
Target 203 DPI: `12 * (203/96) = 25.3 pixels`.

### Rule 2: Coordinate Integrity
Coordinates (X, Y, W, H) in `mm` are converted using exact physical scaling:
`MmScale = TargetDPI / 25.4f`.
Example: `Y=10mm` @ 203 DPI = `80 pixels`.

### Rule 3: Text Safe-Guards
We will enforce a `MaxHeight` for text drawing based on the `FontSize`.
SKCanvas drawing can bleed if metrics are wild. We will `ClipRect` strictly to the Element's bounding box (if provided) or a calculated safe zone.

### Rule 4: Barcode "Best Fit"
*   **1D**: Calculate perfect integer module width `W`. Center horizontally. Stretch Vertically.
*   **2D**: Calculate perfect integer module size `S`. Center in `Min(W, H)` area.

### 4. Implementation Details

We will consolidate `Draw1DMatrix` and `Draw2DMatrix` into improved versions within `LayoutRenderService.cs`.
We will also add **Font Fallback Logging** to see exactly what font is used.

**Font List Order**:
1.  `Arial` (Standard Windows/Linux)
2.  `Helvetica` (Standard Mac)
3.  `PingFang SC` (Mac Chinese)
4.  `Microsoft YaHei` (Windows Chinese)
5.  `WenQuanYi Micro Hei` (Linux Chinese)

