using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ZL.Print.WebAgent.Models.Layout
{
    public class AtomLayoutModel
    {
        public float Width { get; set; } // mm
        public float Height { get; set; } // mm
        public string Unit { get; set; } = "mm";
        public int Dpi { get; set; } = 203; // Dots per inch
        public List<LayoutElement> Elements { get; set; } = new List<LayoutElement>();
    }

    public class LayoutElement
    {
        public string Type { get; set; } = "text"; // text, rect, barcode, line
        public float X { get; set; } // mm
        public float Y { get; set; } // mm
        public float Width { get; set; } // mm
        public float Height { get; set; } // mm
        public float Rotation { get; set; } // degrees

        // Text specific
        public string? Content { get; set; }
        public float? FontSize { get; set; } // pt
        public string FontWeight { get; set; } = "normal"; // normal, bold
        public string? FontFamily { get; set; } = "Arial";
        public string? TextAlign { get; set; } = "left"; // left, center, right
        
        // Barcode specific
        public string? BarcodeType { get; set; } // Code128, QR, etc.

        // Variable Support
        public string SourceMode { get; set; } = "fixed"; // fixed, variable, counter, datetime
        public string? VariableName { get; set; }
        
        // Counter support
        public int? CounterStart { get; set; }
        public int? CounterStep { get; set; }
        public int? CounterPadding { get; set; }

        // DateTime support
        public string? DateFormat { get; set; }

        // Visual Enhancements
        public bool Inverse { get; set; } = false; // 反色打印
        public float LineWeight { get; set; } = 2.0f; // 线条/边框粗细 (pixel)

        public LayoutElement Clone()
        {
            return (LayoutElement)this.MemberwiseClone();
        }
    }

    public class LayoutPrintRequest
    {
        public string TaskId { get; set; } = string.Empty;
        public string Type { get; set; } = "tcp";
        public string Address { get; set; } = string.Empty;
        public string Protocol { get; set; } = "ZPL"; // Default
        public int Dpi { get; set; } = 203; // Default resolution
        public AtomLayoutModel Layout { get; set; } = new AtomLayoutModel();
        public System.Collections.Generic.Dictionary<string, string>? Variables { get; set; }
    }
}
