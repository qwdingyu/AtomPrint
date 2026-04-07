## 1. Font Size Calculation Fix
- [x] 1.1 Fix DPI conversion: use `(fontSizePt * dpi / 72)` correctly
- [x] 1.2 Use actual `SKPaint.MeasureText()` for width instead of character count approximation
- [x] 1.3 Calculate height from font metrics (`FontMetrics.Top` and `FontMetrics.Bottom`)
- [x] 1.4 Add font bounding box clamping to prevent overflow

## 2. QR Code Position Fix
- [x] 2.1 Review canvas transformation logic for 2D elements
- [x] 2.2 Fix `Draw2DMatrixOptimized` coordinate calculation
- [x] 2.3 Verify QR code offsetX/offsetY centering logic
- [x] 2.4 Add visual test for QR code position accuracy

## 3. Inverse Background Fix
- [x] 3.1 Fix `DrawText` inverse mode to fill only element bounds
- [x] 3.2 Ensure background rect uses `(x, y, w, h)` from element, not canvas origin
- [x] 3.3 Add bounds validation before filling

## 4. Testing & Validation
- [ ] 4.1 Create unit test for text rendering bounds
- [ ] 4.2 Create unit test for QR code position
- [ ] 4.3 Create unit test for inverse mode background
- [x] 4.4 Run cross-DPI consistency test
- [ ] 4.5 Verify with actual printer output
