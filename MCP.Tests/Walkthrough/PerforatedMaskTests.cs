using System;
using System.Drawing;
using System.IO;
using System.Text;
using NUnit.Framework;
using RevitMCP.Core.Walkthrough;

namespace RevitMCP.Tests.Walkthrough
{
    /// <summary>D-019：沖孔板 alphaMode=MASK 輸出與 Cutouts 貼圖合成。</summary>
    [TestFixture]
    public class PerforatedMaskTests
    {
        private static string JsonOf(byte[] glb)
        {
            var jsonLength = (int)BitConverter.ToUInt32(glb, 12);
            return Encoding.UTF8.GetString(glb, 20, jsonLength).TrimEnd(' ');
        }

        private static byte[] CheckerPng()
        {
            // 2x2：左上黑（孔）、其餘白（實）
            return CutoutTexture.ComposePng(2, 2, new byte[] { 0, 255, 255, 255 }, 200, 210, 220);
        }

        private static byte[] OneTriangleGlb(Func<GltfBuilder, int> material, bool withImage = true)
        {
            var builder = new GltfBuilder();
            if (withImage)
            {
                builder.AddImage(new GltfImage { Bytes = CheckerPng(), MimeType = "image/png", Name = "cutout" });
            }

            var m = material(builder);
            var tri = new[] { new Vec3(0, 0, 0), new Vec3(1, 0, 0), new Vec3(0, 1, 0) };
            builder.AddTriangles(m, tri, null, new[] { 0, 1, 2 }, new[] { 0.0, 0.0, 1.0, 0.0, 0.0, 1.0 });
            return builder.BuildGlb();
        }

        [Test]
        public void MaskMaterial_WritesAlphaModeMaskCutoffAndOpaqueFactor()
        {
            var json = JsonOf(OneTriangleGlb(b => b.AddMaskMaterial("Perforated", 0.8, 0.8, 0.85, 0, 0.5, -1, -1, -1)));
            StringAssert.Contains("\"alphaMode\":\"MASK\"", json);
            StringAssert.Contains("\"alphaCutoff\":0.5", json);
            StringAssert.Contains("\"baseColorTexture\":{\"index\":0}", json);
            StringAssert.Contains("\"cutout\":true", json);
            StringAssert.DoesNotContain("\"BLEND\"", json);
            // baseColorFactor alpha 固定 1
            StringAssert.Contains(",1]", json);
        }

        [Test]
        public void MaskMaterial_WithoutTexture_FallsBackToOpaque_NoMask()
        {
            var json = JsonOf(OneTriangleGlb(b => b.AddMaskMaterial("NoTex", 0.5, 0.5, 0.5, -1, 0.5, -1, -1, -1), false));
            StringAssert.DoesNotContain("MASK", json);
            StringAssert.DoesNotContain("alphaCutoff", json);
        }

        [Test]
        public void OrdinaryMaterials_OutputUnchanged_NoMaskKeywords()
        {
            var opaque = JsonOf(OneTriangleGlb(b => b.AddMaterial("Wall", 0.5, 0.5, 0.5, 1.0), false));
            var glass = JsonOf(OneTriangleGlb(b => b.AddMaterial("Glass", 0.6, 0.7, 0.8, 0.3), false));
            StringAssert.DoesNotContain("alphaMode", opaque);
            StringAssert.DoesNotContain("cutout", opaque);
            StringAssert.Contains("\"alphaMode\":\"BLEND\"", glass);
            StringAssert.DoesNotContain("MASK", glass);
        }

        [Test]
        public void MaskMaterial_SameInputsShareOneMaterial_DifferentCutoffDoesNot()
        {
            var builder = new GltfBuilder();
            builder.AddImage(new GltfImage { Bytes = CheckerPng(), MimeType = "image/png" });
            var a = builder.AddMaskMaterial("P", 0.8, 0.8, 0.8, 0, 0.5, -1, -1, -1);
            var b = builder.AddMaskMaterial("P", 0.8, 0.8, 0.8, 0, 0.5, -1, -1, -1);
            var c = builder.AddMaskMaterial("P", 0.8, 0.8, 0.8, 0, 0.3, -1, -1, -1);
            Assert.That(b, Is.EqualTo(a));
            Assert.That(c, Is.Not.EqualTo(a));
        }

        [Test]
        public void ComposePng_BlackIsHole_WhiteIsSolid()
        {
            using (var bmp = new Bitmap(new MemoryStream(CheckerPng())))
            {
                Assert.That(bmp.Width, Is.EqualTo(2));
                Assert.That(bmp.GetPixel(0, 0).A, Is.EqualTo(0), "黑像素＝孔");
                Assert.That(bmp.GetPixel(1, 0).A, Is.EqualTo(255), "白像素＝實");
                Assert.That(bmp.GetPixel(1, 1).A, Is.EqualTo(255));
                Assert.That(bmp.GetPixel(1, 1).R, Is.EqualTo(200));
                Assert.That(bmp.GetPixel(1, 1).G, Is.EqualTo(210));
                Assert.That(bmp.GetPixel(1, 1).B, Is.EqualTo(220));
            }
        }

        [Test]
        public void ComposePng_Invert_FlipsAlpha()
        {
            var png = CutoutTexture.ComposePng(2, 1, new byte[] { 0, 255 }, 1, 2, 3, invert: true);
            using (var bmp = new Bitmap(new MemoryStream(png)))
            {
                Assert.That(bmp.GetPixel(0, 0).A, Is.EqualTo(255));
                Assert.That(bmp.GetPixel(1, 0).A, Is.EqualTo(0));
            }
        }

        private static PerforationParams CpcAluminum() => new PerforationParams { Size = 0.3, Space = 0.2, Center = 0.6875, TileFeet = 1.0 };

        [Test]
        public void Pattern_CellSize_IsFourByTwoRowSteps()
        {
            PerforationPattern.CellSizeFeet(CpcAluminum(), out var w, out var h);
            Assert.That(w, Is.EqualTo(0.8).Within(1e-9));
            Assert.That(h, Is.EqualTo(0.4).Within(1e-9));
            // 中埔案量測：列距 6.1 cm ＝ 0.2 ft × 30.48
            Assert.That(0.2 * 30.48, Is.EqualTo(6.1).Within(0.05));
        }

        [Test]
        public void Pattern_HoleFraction_MatchesGeometry_AndHasHolesAtCornerAndCenter()
        {
            var p = CpcAluminum();
            var gray = PerforationPattern.RenderCell(256, 128, p);
            Assert.That(gray.Length, Is.EqualTo(256 * 128));
            // 孔心 (0,0) 在單元角落（週期環繞），第二個孔心 (2s, s) 在單元正中央。
            Assert.That(gray[0], Is.LessThan(40), "角落是孔");
            Assert.That(gray[64 * 256 + 128], Is.LessThan(40), "中央是孔");
            // 兩孔之間（x＝s，y＝s/2 附近）是實心
            Assert.That(gray[32 * 256 + 64], Is.EqualTo(255));
            double sum = 0;
            foreach (var g in gray)
            {
                sum += g;
            }

            var r = PerforationPattern.HoleDiameterFeet(p) / 2.0;
            var expectedHole = 2 * Math.PI * r * r / (0.8 * 0.4);
            Assert.That(1.0 - sum / gray.Length / 255.0, Is.EqualTo(expectedHole).Within(0.01));
        }

        [Test]
        public void Pattern_InvalidParameters_AreRejected()
        {
            Assert.That(PerforationPattern.IsValid(new PerforationParams { Size = 0, Space = 0.2, Center = 0.5, TileFeet = 1 }), Is.False);
            Assert.That(PerforationPattern.IsValid(new PerforationParams { Size = 3, Space = 0.2, Center = 1, TileFeet = 1 }), Is.False, "孔徑超過孔距");
            Assert.That(PerforationPattern.IsValid(CpcAluminum()), Is.True);
            Assert.Throws<ArgumentException>(() => PerforationPattern.RenderCell(8, 8, new PerforationParams { Size = 0, Space = 0.2, Center = 0.5, TileFeet = 1 }));
        }

        [Test]
        public void Pattern_ComposedPng_HasHoleAlpha()
        {
            var gray = PerforationPattern.RenderCell(64, 32, CpcAluminum());
            var png = CutoutTexture.ComposePng(64, 32, gray, 220, 220, 220);
            using (var bmp = new Bitmap(new MemoryStream(png)))
            {
                Assert.That(bmp.GetPixel(0, 0).A, Is.LessThan(40));
                Assert.That(bmp.GetPixel(16, 8).A, Is.EqualTo(255));
            }
        }

        [Test]
        public void ComposePng_BadSizes_Throw()
        {
            Assert.Throws<ArgumentException>(() => CutoutTexture.ComposePng(2, 2, new byte[3], 0, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => CutoutTexture.ComposePng(0, 2, new byte[0], 0, 0, 0));
        }
    }
}
