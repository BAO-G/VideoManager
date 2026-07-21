using FluentAssertions;
using VideoManager.Core.Constants;
using Xunit;

namespace VideoManager.Core.Tests;

/// <summary>
/// 视频格式识别测试。
/// </summary>
public class VideoFormatsTests
{
    [Theory]
    [InlineData(".mp4")]
    [InlineData(".MP4")]
    [InlineData(".mkv")]
    [InlineData(".MKV")]
    [InlineData(".avi")]
    [InlineData(".mov")]
    [InlineData(".wmv")]
    [InlineData(".flv")]
    [InlineData(".webm")]
    [InlineData(".m4v")]
    [InlineData(".ts")]
    [InlineData(".m2ts")]
    [InlineData(".3gp")]
    public void IsSupported_WithCommonVideoExtension_ShouldReturnTrue(string ext)
    {
        VideoFormats.IsSupported(ext).Should().BeTrue();
    }

    [Theory]
    [InlineData(".txt")]
    [InlineData(".jpg")]
    [InlineData(".png")]
    [InlineData(".pdf")]
    [InlineData(".docx")]
    [InlineData(".mp3")]
    [InlineData(".wav")]
    [InlineData("")]
    [InlineData(null)]
    public void IsSupported_WithNonVideoExtension_ShouldReturnFalse(string? ext)
    {
        VideoFormats.IsSupported(ext).Should().BeFalse();
    }

    [Theory]
    [InlineData("mp4")]   // 无点前缀应自动补全
    [InlineData("mkv")]
    public void IsSupported_WithoutDot_ShouldAutoPrepend(string ext)
    {
        VideoFormats.IsSupported(ext).Should().BeTrue();
    }
}
