using TrayCharge.Core.Config;

namespace TrayCharge.Tests;

/// <summary>
/// Covers the platform-neutral window-material resolution used by the settings
/// and flyout windows. On macOS the Acrylic/Blur hints are backed by a native
/// NSVisualEffectView, on Windows 11 by Mica/acrylic, and elsewhere by
/// compositor blur — the resolver must never offer levels the platform lacks.
/// </summary>
public class WindowMaterialResolverTests
{
    [Theory]
    [InlineData(WindowMaterial.Mica)]
    [InlineData(WindowMaterial.MicaAlt)]
    public void Mica_Windows_PrefersMica_ThenAcrylic_Blur_Opaque(WindowMaterial material)
    {
        var hints = WindowMaterialResolver.Resolve(material, MaterialPlatform.Windows);
        Assert.Equal(
            new[] { TransparencyRequest.Mica, TransparencyRequest.Acrylic, TransparencyRequest.Blur, TransparencyRequest.None },
            hints);
    }

    [Theory]
    [InlineData(WindowMaterial.Mica)]
    [InlineData(WindowMaterial.MicaAlt)]
    public void Mica_Mac_NeverOffersMica_UsesVibrancyHints(WindowMaterial material)
    {
        var hints = WindowMaterialResolver.Resolve(material, MaterialPlatform.Mac);
        Assert.DoesNotContain(TransparencyRequest.Mica, hints);
        Assert.Contains(TransparencyRequest.Acrylic, hints);
        Assert.Contains(TransparencyRequest.Blur, hints);
        Assert.Equal(TransparencyRequest.None, hints[hints.Count - 1]);
    }

    [Theory]
    [InlineData(WindowMaterial.Mica)]
    [InlineData(WindowMaterial.Acrylic)]
    [InlineData(WindowMaterial.Blur)]
    public void Linux_Hints_EndWithOpaqueFallback(WindowMaterial material)
    {
        var hints = WindowMaterialResolver.Resolve(material, MaterialPlatform.Linux);
        Assert.Equal(TransparencyRequest.None, hints[hints.Count - 1]);
        Assert.DoesNotContain(TransparencyRequest.Mica, hints);
    }

    [Fact]
    public void Acrylic_WindowsAndMac_FallBackToPlainBlur()
    {
        foreach (var platform in new[] { MaterialPlatform.Windows, MaterialPlatform.Mac })
        {
            var hints = WindowMaterialResolver.Resolve(WindowMaterial.Acrylic, platform);
            Assert.Equal(TransparencyRequest.Acrylic, hints[0]);
            Assert.Contains(TransparencyRequest.Blur, hints);
            Assert.Equal(TransparencyRequest.None, hints[hints.Count - 1]);
        }
    }

    [Fact]
    public void Blur_AlwaysPlainBlurThenOpaque()
    {
        foreach (var platform in Enum.GetValues<MaterialPlatform>())
        {
            Assert.Equal(
                new[] { TransparencyRequest.Blur, TransparencyRequest.None },
                WindowMaterialResolver.Resolve(WindowMaterial.Blur, platform));
        }
    }

    [Fact]
    public void Clear_OffersTransparent_ThenOpaque()
    {
        foreach (var platform in Enum.GetValues<MaterialPlatform>())
        {
            Assert.Equal(
                new[] { TransparencyRequest.Transparent, TransparencyRequest.None },
                WindowMaterialResolver.Resolve(WindowMaterial.Clear, platform));
        }
    }

    [Fact]
    public void Opaque_IsSingleNoneLevel()
    {
        foreach (var platform in Enum.GetValues<MaterialPlatform>())
        {
            Assert.Equal(
                new[] { TransparencyRequest.None },
                WindowMaterialResolver.Resolve(WindowMaterial.Opaque, platform));
        }
    }

    [Fact]
    public void EveryResolution_EndsWithOpaqueFallback()
    {
        foreach (var material in Enum.GetValues<WindowMaterial>())
        foreach (var platform in Enum.GetValues<MaterialPlatform>())
        {
            var hints = WindowMaterialResolver.Resolve(material, platform);
            Assert.NotEmpty(hints);
            Assert.Equal(TransparencyRequest.None, hints[hints.Count - 1]);
        }
    }

    [Fact]
    public void ComputeTintAlpha_OpaqueOrNone_IsFullyOpaque()
    {
        Assert.Equal(255, WindowMaterialResolver.ComputeTintAlpha(WindowMaterial.Opaque, TransparencyRequest.Blur, 0.5));
        Assert.Equal(255, WindowMaterialResolver.ComputeTintAlpha(WindowMaterial.Mica, TransparencyRequest.None, 0.5));
    }

    [Theory]
    [InlineData(1.0, 255)]
    [InlineData(0.5, 127)]
    [InlineData(0.1, 25)]
    [InlineData(0.0, 10)]   // tint must stay at least faintly visible
    [InlineData(-1.0, 10)]
    [InlineData(double.NaN, 10)]
    public void ComputeTintAlpha_EffectWindows_FollowsTintWithFloor(double tintOpacity, int expected)
    {
        Assert.Equal(expected, WindowMaterialResolver.ComputeTintAlpha(WindowMaterial.Acrylic, TransparencyRequest.Acrylic, tintOpacity));
    }

    [Fact]
    public void ComputeTintAlpha_HighTintOnEffectWindow_StaysCapped()
    {
        var alpha = WindowMaterialResolver.ComputeTintAlpha(WindowMaterial.Blur, TransparencyRequest.Blur, 1.0);
        Assert.Equal(255, alpha);
        var half = WindowMaterialResolver.ComputeTintAlpha(WindowMaterial.Blur, TransparencyRequest.Blur, 0.5);
        Assert.True(half < 255);
    }
}
