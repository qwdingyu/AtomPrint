namespace ZL.Print.Contracts
{
    /// <summary>
    /// 图像抖动模式 (Dithering Modes)
    /// 用于将灰度图像转换为打印机所需的黑白二值位图
    /// </summary>
    public enum DitheringMode
    {
        /// <summary>
        /// 无抖动：直接使用阈值判断 (128)。适合矢量文字、条码。
        /// </summary>
        None,

        /// <summary>
        /// Floyd-Steinberg：标准扩散算法。适合灰度平滑的照片。
        /// </summary>
        FloydSteinberg,

        /// <summary>
        /// Atkinson：苹果早期开发的高性能算法。适合热敏打印机，边缘更锐利，对比度更高。
        /// </summary>
        Atkinson,

        /// <summary>
        /// Burkes：比 Floyd-Steinberg 更快的误差扩散，噪点分布不同。
        /// </summary>
        Burkes
    }
}
