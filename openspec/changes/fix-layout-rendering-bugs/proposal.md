# Change: Fix Layout Rendering Bugs

## Why
The label printing renderer has critical rendering issues that produce unusable output:
- **Font size too large**: Text renders oversized, causing overflow and unreadable content
- **QR code position incorrect**: 2D barcodes render at wrong coordinates, misaligned with layout
- **Black background issue**: Text with `Inverse=true` renders entire background black instead of correct element bounds

These bugs prevent the system from producing usable printed labels.

## What Changes
- Fix font size calculation using DPI-aware conversion and proper font metrics
- Fix QR code and 2D barcode coordinate transformation in canvas
- Fix inverse text background rendering to respect element bounds
- Add bounds validation to prevent element overflow
- Add rendering tests to catch these issues

## Impact
- Affected spec: `layout-rendering`
- Affected files:
  - `WebAgent/Services/Layout/LayoutRenderService.cs`
  - `WebAgent/Samples/ZplStylesDemo.cs`
- Breaking: No (bug fix restoring spec behavior)
