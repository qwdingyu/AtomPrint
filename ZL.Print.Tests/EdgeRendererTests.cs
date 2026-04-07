using Xunit;
using ZL.Print.Core;
using SkiaSharp;
using System.IO;

namespace ZL.Print.Tests
{
    public class EdgeRendererTests
    {
        [Fact]
        public void RenderText_ShouldReturnValidBitmap()
        {
            // Arrange
            string text = "测试文本 Test";
            float fontSize = 12;

            // Act
            using (var bmp = EdgeRenderer.RenderText(text, "Arial", fontSize))
            {
                // Assert
                Assert.NotNull(bmp);
                Assert.True(bmp.Width > 0);
                Assert.True(bmp.Height > 0);
            }
        }

        [Fact]
        public void RenderText_WithEmptyString_ShouldReturnMinimalBitmap()
        {
            // Act
            using (var bmp = EdgeRenderer.RenderText("", "Arial", 12))
            {
                // Assert
                Assert.NotNull(bmp);
                Assert.Equal(1, bmp.Width);
                Assert.Equal(1, bmp.Height);
            }
        }

        [Fact]
        public void RenderText_ChineseCharacters_ShouldRender()
        {
            // 这个测试验证中文字符是否能被渲染（不一定能验证字体是否正确，但能确保不崩溃并产生宽度）
            string text = "你好，世界";
            
            using (var bmp = EdgeRenderer.RenderText(text, "NonExistentFont", 24))
            {
                Assert.True(bmp.Width > 50); // 5个汉字在24pt下肯定大于50px
            }
        }

        [Fact]
        public void Rotate_ShouldChangeDimensions()
        {
            // Arrange
            using (var bmp = new SKBitmap(100, 50))
            {
                // Act
                using (var rotated = EdgeRenderer.Rotate(bmp, 90))
                {
                    // Assert
                    Assert.Equal(50, rotated.Width);
                    Assert.Equal(100, rotated.Height);
                }
            }
        }
    }
}
