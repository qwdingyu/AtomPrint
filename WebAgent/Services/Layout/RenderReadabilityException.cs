using System;

namespace ZL.Print.WebAgent.Services.Layout
{
    public sealed class RenderReadabilityAdvice
    {
        public string SymbolCategory { get; set; } = string.Empty; // 1D | 2D
        public int? ElementIndex { get; set; }
        public string? ElementType { get; set; }
        public string? ContentPreview { get; set; }
        public float? XMm { get; set; }
        public float? YMm { get; set; }
        public float? WidthMm { get; set; }
        public float? HeightMm { get; set; }
        public int TargetDpi { get; set; }
        public int CurrentModulePx { get; set; }
        public int RequiredModulePx { get; set; }
        public float? SuggestedMinWidthMm { get; set; }
        public float? SuggestedMinHeightMm { get; set; }
        public string? SuggestedAction { get; set; }
    }

    public sealed class RenderReadabilityException : InvalidOperationException
    {
        public string ErrorCode { get; }
        public RenderReadabilityAdvice? Advice { get; }

        public RenderReadabilityException(
            string message,
            string errorCode,
            RenderReadabilityAdvice? advice = null)
            : base(message)
        {
            ErrorCode = errorCode;
            Advice = advice;
        }
    }
}
