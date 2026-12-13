using System;
using System.Linq;
using NUnit.Framework;
using RevitDrawingExport.Core;

namespace DrawingExport.Tests
{
    /// <summary>
    /// 0.7.4：CreateSection 輸入約定（SectionMath.ToCreateSectionInput）與樹冠參數名稱判斷（CanopyMath）。
    /// 約定來自 0.7.3 實機（Revit 2024，視圖 677684）：輸入的 (BasisX, BasisY, BasisZ) 讀回為 (−BasisX, BasisY, −BasisZ)，
    /// 世界體積不變，原點移到近面左下角、局部 Min＝(0,0,−深度)、Max＝(寬,高,0)。下面的 RevitReadback 用這個模型重現實機數字。
    /// </summary>
    [TestFixture]
    public class SectionInputCanopyTests
    {
        private sealed class Frame { public Vec3 Origin, X, Y, Z; public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ; }

        // 實機來源剖面（0.7.3 的 plain.json view.sectionBox）
        private static SectionPlan SourcePlan(Vec3? newOrigin = null, Vec3? newDir = null, double? far = null)
        {
            return SectionMath.Plan(new Vec3(-26.422714, 5.75, 22.708333), new Vec3(1, 0, 0), new Vec3(0, 0, 1), new Vec3(0, -1, 0),
                -88.743953, -42.791667, -49.933562, 96.839381, 51.625, 0.0, newOrigin, newDir, null, null, far);
        }

        private static Vec3 W(Frame f, double x, double y, double z) { return f.Origin + f.X * x + f.Y * y + f.Z * z; }

        /// <summary>模型：CreateSection 的輸入框 → 讀回的 CropBox（世界體積不變；(X,Y,Z) → (−X,Y,−Z)；原點在近面左下角）。</summary>
        private static Frame RevitReadback(Frame inp)
        {
            var o = new Frame { X = inp.X * -1.0, Y = inp.Y, Z = inp.Z * -1.0 };
            double minR = double.MaxValue, minU = double.MaxValue, maxR = double.MinValue, maxU = double.MinValue, minD = double.MaxValue, maxD = double.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var p = W(inp, (i & 1) == 0 ? inp.MinX : inp.MaxX, (i & 2) == 0 ? inp.MinY : inp.MaxY, (i & 4) == 0 ? inp.MinZ : inp.MaxZ);
                // 以輸入原點為基準量（輸出原點尚未決定）
                var d = p - inp.Origin;
                double r = d.Dot(o.X), u = d.Dot(o.Y), v = d.Dot(o.Z);
                minR = Math.Min(minR, r); maxR = Math.Max(maxR, r);
                minU = Math.Min(minU, u); maxU = Math.Max(maxU, u);
                minD = Math.Min(minD, v); maxD = Math.Max(maxD, v);
            }
            // 近面＝沿讀回 ViewDirection（朝向觀看者）最大的那一面，局部 z＝0；遠面 z＝−深度
            o.Origin = inp.Origin + o.X * minR + o.Y * minU + o.Z * maxD;
            o.MinX = 0; o.MaxX = maxR - minR; o.MinY = 0; o.MaxY = maxU - minU; o.MinZ = -(maxD - minD); o.MaxZ = 0;
            return o;
        }

        private static Frame ToFrame(SectionInput s)
        {
            return new Frame { Origin = s.Origin, X = s.BasisX, Y = s.BasisY, Z = s.BasisZ, MinX = s.MinX, MinY = s.MinY, MinZ = s.MinZ, MaxX = s.MaxX, MaxY = s.MaxY, MaxZ = s.MaxZ };
        }

        private static Frame ToFrame(SectionPlan s)
        {
            return new Frame { Origin = s.Origin, X = s.Right, Y = s.Up, Z = s.ViewDir, MinX = s.MinX, MinY = s.MinY, MinZ = s.MinZ, MaxX = s.MaxX, MaxY = s.MaxY, MaxZ = s.MaxZ };
        }

        private static void AssertVec(Vec3 expected, Vec3 actual, double tol = 1e-6)
        {
            Assert.AreEqual(expected.X, actual.X, tol); Assert.AreEqual(expected.Y, actual.Y, tol); Assert.AreEqual(expected.Z, actual.Z, tol);
        }

        // ---------------------------------------------------------------- 模型驗證：0.7.3 輸入重現實機的反向／原點落在遠裁面
        [Test]
        public void Model_Reproduces073Readback_ForIdentity()
        {
            var plan = SourcePlan();
            var rb = RevitReadback(ToFrame(plan));       // 0.7.3 直接把 plan 當輸入
            AssertVec(new Vec3(-1, 0, 0), rb.X); AssertVec(new Vec3(0, 1, 0), rb.Z);     // 實機：right=(−1,0,0)、viewDir=(0,1,0)
            AssertVec(new Vec3(70.416667, 55.683562, -20.083333), rb.Origin);            // 實機：origin
            Assert.AreEqual(185.583334, rb.MaxX, 1e-5); Assert.AreEqual(94.416667, rb.MaxY, 1e-5); Assert.AreEqual(-49.933562, rb.MinZ, 1e-6);
        }

        // ---------------------------------------------------------------- 0.7.4：轉換後讀回＝期望
        private static void AssertReadbackMatchesPlan(SectionPlan plan)
        {
            var rb = RevitReadback(ToFrame(SectionMath.ToCreateSectionInput(plan)));
            AssertVec(plan.Right, rb.X); AssertVec(plan.Up, rb.Y); AssertVec(plan.ViewDir, rb.Z);
            // 近面（局部 z＝0）的位置沿視向＝期望近面（plan.Origin + ViewDir*MaxZ）
            var nearExp = plan.Origin + plan.ViewDir * plan.MaxZ;
            Assert.AreEqual(0.0, (rb.Origin - nearExp).Dot(plan.ViewDir), 1e-6);
            // 深度與寬高
            Assert.AreEqual(plan.MaxZ - plan.MinZ, rb.MaxZ - rb.MinZ, 1e-6);
            Assert.AreEqual(plan.MaxX - plan.MinX, rb.MaxX - rb.MinX, 1e-6);
            Assert.AreEqual(plan.MaxY - plan.MinY, rb.MaxY - rb.MinY, 1e-6);
            // 世界體積：期望框的 8 個角都落在讀回框內
            for (int i = 0; i < 8; i++)
            {
                var p = W(ToFrame(plan), (i & 1) == 0 ? plan.MinX : plan.MaxX, (i & 2) == 0 ? plan.MinY : plan.MaxY, (i & 4) == 0 ? plan.MinZ : plan.MaxZ);
                var d = p - rb.Origin;
                Assert.GreaterOrEqual(d.Dot(rb.X), -1e-6); Assert.LessOrEqual(d.Dot(rb.X), rb.MaxX + 1e-6);
                Assert.GreaterOrEqual(d.Dot(rb.Y), -1e-6); Assert.LessOrEqual(d.Dot(rb.Y), rb.MaxY + 1e-6);
                Assert.GreaterOrEqual(d.Dot(rb.Z), rb.MinZ - 1e-6); Assert.LessOrEqual(d.Dot(rb.Z), 1e-6);
            }
        }

        [Test] public void Input_Identity_ReadsBackAsSource() { AssertReadbackMatchesPlan(SourcePlan()); }

        [Test]
        public void Input_Identity_MatchesRealSourceBox()
        {
            // 實機 plain 的 sectionBox：origin(−26.422714, 5.75, 22.708333)、viewDir (0,−1,0)；讀回近面中心沿 viewDir 的位置必須＝來源（shiftFt≈0）
            var plan = SourcePlan();
            var rb = RevitReadback(ToFrame(SectionMath.ToCreateSectionInput(plan)));
            Assert.AreEqual(0.0, (rb.Origin - new Vec3(-26.422714, 5.75, 22.708333)).Dot(new Vec3(0, -1, 0)), 1e-6);
            Assert.AreEqual(1.0, rb.Z.Dot(new Vec3(0, -1, 0)), 1e-9);                    // dirDot = 1
            Assert.AreEqual(49.933562, rb.MaxZ - rb.MinZ, 1e-6);                          // farOk
        }

        [Test]
        public void Input_ShiftPlusMinus10_MovesNearPlane()
        {
            foreach (double k in new[] { 10.0, -10.0 })
            {
                var origin = new Vec3(-26.422714, 5.75 - k, 22.708333);                    // 沿 viewDir(0,−1,0) 平移 k ft
                var plan = SourcePlan(newOrigin: origin);
                AssertReadbackMatchesPlan(plan);
                var rb = RevitReadback(ToFrame(SectionMath.ToCreateSectionInput(plan)));
                Assert.AreEqual(k, (rb.Origin - new Vec3(-26.422714, 5.75, 22.708333)).Dot(new Vec3(0, -1, 0)), 1e-6);   // shiftFt = ±10
            }
        }

        [Test]
        public void Input_Flip_ReadsBackOppositeOfSource()
        {
            var plan = SourcePlan(newDir: new Vec3(0, 1, 0));
            AssertReadbackMatchesPlan(plan);
            var rb = RevitReadback(ToFrame(SectionMath.ToCreateSectionInput(plan)));
            AssertVec(new Vec3(0, 1, 0), rb.Z);                                           // viewDirOut ＝ −source
            Assert.AreEqual(-1.0, rb.Z.Dot(new Vec3(0, -1, 0)), 1e-9);                    // 對來源 dot ＝ −1；對期望 dot ＝ +1
            AssertVec(new Vec3(-1, 0, 0), rb.X);                                          // right ＝ −source.right
        }

        [Test]
        public void Input_Far15_KeepsNearPlaneAndDepth15()
        {
            var plan = SourcePlan(far: 15);
            AssertReadbackMatchesPlan(plan);
            var rb = RevitReadback(ToFrame(SectionMath.ToCreateSectionInput(plan)));
            Assert.AreEqual(15.0, rb.MaxZ - rb.MinZ, 1e-9);
            Assert.AreEqual(0.0, (rb.Origin - new Vec3(-26.422714, 5.75, 22.708333)).Dot(new Vec3(0, -1, 0)), 1e-6);
        }

        [Test]
        public void Input_IsRightHanded()
        {
            foreach (var plan in new[] { SourcePlan(), SourcePlan(newDir: new Vec3(0, 1, 0)), SourcePlan(newDir: new Vec3(1, -1, 0)) })
            {
                var s = SectionMath.ToCreateSectionInput(plan);
                var c = s.BasisX.Cross(s.BasisY);
                AssertVec(s.BasisZ, c, 1e-9);                                             // X × Y ＝ Z
                Assert.AreEqual(0.0, s.BasisZ.Dot(plan.ViewDir) + 1.0, 1e-9);             // Z ＝ −ViewDir（看向的方向）
                Assert.Less(s.MinZ, s.MaxZ); Assert.Less(s.MinX, s.MaxX);
            }
        }

        [Test]
        public void Input_DiagonalDir_ReadsBackAsPlan() { AssertReadbackMatchesPlan(SourcePlan(newDir: new Vec3(1, -1, 0))); }

        // ---------------------------------------------------------------- CanopyMath
        [TestCase("Canopy Diameter", true)]
        [TestCase("canopy width", true)]
        [TestCase("Crown Spread", true)]
        [TestCase("Spread", true)]
        [TestCase("Diameter", true)]
        [TestCase("Trunk Radius", true)]
        [TestCase("樹冠直徑", true)]
        [TestCase("冠幅", true)]
        [TestCase("樹徑", true)]
        [TestCase("Height", false)]
        [TestCase("Plant Height", false)]
        [TestCase("Comments", false)]
        [TestCase("Mark", false)]
        [TestCase("樹高", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void CanopyParamName(string name, bool expected)
        {
            Assert.AreEqual(expected, CanopyMath.IsCanopyParamName(name));
        }

        [Test]
        public void CanopyRec_ToJObject_HasBboxTypeParams()
        {
            var c = new CanopyRec { Bbox3d = new[] { 0.0, 0.0, 0.0, 10.0, 12.0, 30.0 }, Family = "RPC Tree", Type = "Maple" };
            c.Params.Add(new CanopyParam { Name = "Canopy Diameter", Scope = "type", DataType = "autodesk.spec.aec:length-2.0.0", IsLength = true, Value = 8.0, Display = "8' - 0\"" });
            var o = c.ToJObject();
            Assert.AreEqual("Maple", (string)o["type"]); Assert.AreEqual("RPC Tree", (string)o["family"]);
            Assert.AreEqual(6, o["bbox3d"].Count());
            Assert.AreEqual(10.0, (double)o["bboxSizeFt"][0], 1e-9); Assert.AreEqual(12.0, (double)o["bboxSizeFt"][1], 1e-9); Assert.AreEqual(30.0, (double)o["bboxSizeFt"][2], 1e-9);
            Assert.AreEqual(5.0, (double)o["bboxCenterXy"][0], 1e-9); Assert.AreEqual(6.0, (double)o["bboxCenterXy"][1], 1e-9);
            Assert.AreEqual(8.0, (double)o["params"][0]["valueFt"], 1e-9);
            Assert.AreEqual("type", (string)o["params"][0]["scope"]);
        }
    }
}
