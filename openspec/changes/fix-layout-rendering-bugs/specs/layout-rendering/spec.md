## MODIFIED Requirements

### Requirement: Text Element Rendering
The system SHALL render text elements at the correct size and position.

#### Scenario: Font size respects DPI
- **WHEN** a text element with `FontSize=24` is rendered at 203 DPI
- **THEN** the rendered text SHALL be approximately 24 * 203 / 72 = 68 pixels tall
- **AND** the text SHALL fit within the element bounds specified by Width/Height

#### Scenario: Text position matches layout coordinates
- **WHEN** a text element is positioned at X=5, Y=10 (mm)
- **THEN** the rendered text SHALL appear at the corresponding pixel position
- **AND** the text SHALL NOT overflow beyond the label boundaries

### Requirement: Inverse Text Background
The system SHALL render inverse (white-on-black) text with background only within the element bounds.

#### Scenario: Inverse text background respects element bounds
- **WHEN** a text element has `Inverse=true`, X=5, Y=10, Width=50, Height=15
- **THEN** the black background SHALL be a rectangle of exactly 50x15 pixels at that position
- **AND** the background SHALL NOT extend beyond the element bounds

### Requirement: QR Code Position
The system SHALL render QR codes at the exact coordinates specified in the layout.

#### Scenario: QR code renders at layout position
- **WHEN** a QR code element is positioned at X=55, Y=25 with Width=20, Height=20
- **THEN** the QR code SHALL be centered within the 20x20mm area
- **AND** all QR code modules SHALL be within the specified bounds

#### Scenario: QR code modules are square
- **WHEN** a QR code is rendered at any supported DPI (203/300/600)
- **THEN** all modules SHALL be approximately square pixels
- **AND** the aspect ratio SHALL be within 0.99-1.01 of 1.0
