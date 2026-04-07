using System;
using SkiaSharp;

namespace ZL.Print.Contracts
{
    /// <summary>
    /// Defines the strategy for interacting with a specific printer command language (ZPL, TSPL, CPCL, etc.).
    /// </summary>
    public interface IPrinterProtocol : IDisposable
    {
        /// <summary>
        /// The name of the protocol (e.g., "ZPL", "ZPL").
        /// </summary>
        string ProtocolName { get; }

        /// <summary>
        /// Gets the command bytes to query the printer status.
        /// (e.g., "~HS" for ZPL, "!?" for TSPL)
        /// </summary>
        byte[] GetStatusCommand();

        /// <summary>
        /// Parses the raw response from the printer into a standardized status object.
        /// </summary>
        /// <param name="receivedData">The raw bytes received from the printer.</param>
        /// <returns>Standardized PrinterStatus.</returns>
        PrinterStatus ParseStatus(byte[] receivedData);

        /// <summary>
        /// Generates the raw command to print an image at the specified coordinates.
        /// This handles pixel conversion, compression, and command formatting.
        /// </summary>
        /// <param name="image">The SKBitmap to print.</param>
        /// <param name="x">X coordinate (dots).</param>
        /// <param name="y">Y coordinate (dots).</param>
        /// <param name="useDithering">Whether to apply dithering (recommended for photos/PDFs).</param>
        /// <returns>The fully formatted command bytes.</returns>
        byte[] GenerateImageCommand(SKBitmap image, int x, int y, DitheringMode dithering = DitheringMode.None);

        /// <summary>
        /// [Low-Level] Generates the raw command to print an image from raw BGRA pixel data.
        /// This allows cross-platform usage without System.Drawing.Bitmap dependency.
        /// </summary>
        /// <param name="bgraPixels">Raw pixel data (BGRA format, 4 bytes per pixel).</param>
        /// <param name="width">Image width in pixels.</param>
        /// <param name="height">Image height in pixels.</param>
        /// <param name="x">X coordinate (dots).</param>
        /// <param name="y">Y coordinate (dots).</param>
        /// <param name="useDithering">Whether to apply dithering.</param>
        /// <returns>The fully formatted command bytes.</returns>
        byte[] GenerateImageCommand(byte[] bgraPixels, int width, int height, int x, int y, DitheringMode dithering = DitheringMode.None);

        /// <summary>
        /// Gets the command bytes to query the printer's odometer (total label length printed).
        /// </summary>
        byte[] GetOdometerCommand();

        /// <summary>
        /// Parses the odometer value from the printer's response.
        /// </summary>
        /// <param name="receivedData">Raw bytes from printer.</param>
        /// <returns>Distance in millimeters (or closest standard unit).</returns>
        long ParseOdometer(byte[] receivedData);

        // Future abstractions can be added here:
        // string GenerateTextCommand(string text, int x, int y, ...);
        // string GenerateBarcodeCommand(...);
    }
}
