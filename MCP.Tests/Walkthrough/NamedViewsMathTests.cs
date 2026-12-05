using NUnit.Framework;
using RevitMCP.Core.Walkthrough;

namespace RevitMCP.Tests.Walkthrough
{
    [TestFixture]
    public class NamedViewsMathTests
    {
        [Test]
        public void FarClipMeters_PerspectiveActive_ConvertsFeetToMetersRoundedToMillimeter()
        {
            // 100 ft = 30.48 m
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 100.0), Is.EqualTo(30.48));
            // 32.8084 ft ≈ 10.000 m
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 32.8084), Is.EqualTo(10.0).Within(0.0005));
            // 取到小數第三位
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 12.3456789), Is.EqualTo(3.763).Within(1e-9));
        }

        [Test]
        public void FarClipMeters_UnknownActiveFlag_TreatedAsActive()
        {
            Assert.That(NamedViewsMath.FarClipMeters(true, null, 50.0), Is.EqualTo(15.24));
        }

        [Test]
        public void FarClipMeters_Orthographic_IsOmitted()
        {
            Assert.That(NamedViewsMath.FarClipMeters(false, true, 100.0), Is.Null);
        }

        [Test]
        public void FarClipMeters_FarClipOff_IsOmitted()
        {
            Assert.That(NamedViewsMath.FarClipMeters(true, false, 100.0), Is.Null);
        }

        [TestCase(null)]
        [TestCase(0.0)]
        [TestCase(-5.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void FarClipMeters_MissingOrInvalidOffset_IsOmitted(double? offsetFeet)
        {
            Assert.That(NamedViewsMath.FarClipMeters(true, true, offsetFeet), Is.Null);
        }

        [Test]
        public void FarClipMeters_RangeBoundariesMatchWebsiteContract()
        {
            // 0.5 m ≈ 1.64042 ft；2000 m ≈ 6561.68 ft
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 1.64042), Is.EqualTo(0.5).Within(0.0005));
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 1.0), Is.Null, "0.305 m 低於 0.5 m");
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 6561.68), Is.EqualTo(2000.0).Within(0.0005));
            Assert.That(NamedViewsMath.FarClipMeters(true, true, 7000.0), Is.Null, "2133.6 m 超過 2000 m");
        }
    }
}
